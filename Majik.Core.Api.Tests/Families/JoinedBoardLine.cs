using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Tokens;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Arranges and observes the printed subjects of the joined board instructions (CR 608.2b–c, 611.2c).</summary>
internal sealed partial class JoinedBoardLine
{
    [GeneratedRegex(@"(?:\. (?:Then )?|, then |, and (?=(?:target|put|you|draw|discard|scry|gain|destroy|exile|tap|untap|return|create)\b)| and (?=(?:target |put |you |.+? deals )))"
        + @"(?=(?:[^""]*""[^""]*"")*[^""]*$)", RegexOptions.CultureInvariant)]
    private static partial Regex Joints();

    [GeneratedRegex(@"^(?<who>.+?) get[s]? (?<power>[+-]\d+)/(?<toughness>[+-]\d+)(?: and gains? (?<keyword>[a-z ,]+?))? until end of turn$|^(?<who>.+?) gains? (?<keyword>[a-z ,]+?) until end of turn$")]
    private static partial Regex Strength();

    [GeneratedRegex(@"^(?<verb>destroy|exile|you may tap or untap|tap|untap|counter) (?<who>.+)$|^(?<who>.+?) (?<verb>can't block) this turn$|^return (?<who>.+?) to (?<destination>the battlefield(?: tapped)?|your hand|its owner's hand|their owners' hands)$")]
    private static partial Regex BoardVerb();

    [GeneratedRegex(@"^put (?<count>a|two) (?<counter>[+-]1/[+-]1) counters? on (?<who>.+)$|^.+ deals (?<count>\d+) damage to (?<who>.+)$")]
    private static partial Regex Mark();

    [GeneratedRegex(@"^amass (?<kind>[a-z]+) (?<count>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Amass();

    [GeneratedRegex(@"^(?<who>target player) draws (?<count>a|one|two|three|four|\d+) cards?$|^(?:you )?(?<verb>draw|discard|scry|surveil|gain) (?<count>a|one|two|three|four|\d+)(?: cards?| life)?$|^(?<who>each opponent) loses (?<count>\d+) life$")]
    private static partial Regex SeatVerb();

    [GeneratedRegex(@"^you skip your next (?:(?<count>two|three|four|five) turns|turn)$")]
    private static partial Regex Skip();

    [GeneratedRegex(@"^(?:up to (?<count>one|two|three) )?(?:another |other )?target(?: |$)|^any target$")]
    private static partial Regex Target();

    [GeneratedRegex(@"^(?<group>attacking creatures|(?:all )?creatures you control|[A-Z]\w*(?: creatures)? you control)$")]
    private static partial Regex Group();

    private sealed record Part(string Verb, string Who = "", int Count = 0, int Power = 0, int Toughness = 0,
        string Detail = "", TokenWords? Tokens = null, QuotedTokenEvidence? Quoted = null)
    {
        public bool Aims => Target().IsMatch(Who);
        public bool AGroup => Group().IsMatch(Who);
        public bool Source => Who is "this creature" or "this artifact" or "~";
        public bool Graveyard => Who.EndsWith(" from your graveyard", StringComparison.Ordinal);
        public int Picks => Target().Match(Who).Groups["count"].Value is { Length: > 0 } count ? Number(count) : 1;
    }

    private readonly Part[] _parts;
    private JoinedBoardLine(Part[] parts) => _parts = parts;

    internal static JoinedBoardLine? Read(string words, string? name = null)
    {
        if (name is not null)
            words = words.Replace(" on " + name.Split(',')[0] + ".", " on ~.", StringComparison.Ordinal)
                .Replace("Exile " + name + ".", "Exile ~.", StringComparison.Ordinal);
        var parts = Joints().Split(words.TrimEnd('.')).Select(ReadPart).ToArray();
        if (parts.Length is < 2 or > 3 || parts.Any(part => part is null)) return null;
        var known = parts.OfType<Part>().ToArray();
        // Cards exiled from a graveyard are JoinedInstructionObservation's to arrange, not a permanent of this board.
        if (known.Any(part => part.Verb == "exile" && part.Who.Contains("graveyard", StringComparison.Ordinal))) return null;
        if (known.Any(part => part.Quoted is not null) && !known.Any(part => part.Graveyard)) return null;
        return known.Any(part => IsAction(part.Verb)) || known.Count(part => part.Aims) == 2
            || known is [{ Verb: "change", Source: true }, { Verb: "change", Aims: true }]
            || known.Any(part => part.Graveyard || part.AGroup)
            || known.Any(part => part is { Verb: "tap" or "bounce" or "exile" or "change" or "return-self" })
                && known.Any(part => part is { Verb: "scry" or "draw" or "gain" or "mark" or "return-self" or "create" or "skip" })
            ? new JoinedBoardLine(known) : null;
    }

    internal static JoinedBoardLine? ReadSpell(string printed, string name) => Read(printed, name) is { } line
        && (line._parts.Any(part => part.Graveyard || IsAction(part.Verb))
            || line._parts.All(part => part.Verb != "discard")
                && (line._parts.Count(part => part.Aims) > 1
                    || line._parts.Any(part => part.AGroup || part is { Verb: "bounce", Picks: > 1 }))) ? line : null;

    internal static JoinedBoardLine? ReadActionSpell(string printed, string name) => Read(printed, name) is { } line
        && line._parts.Any(part => IsAction(part.Verb)) ? line : null;

    internal bool PlaysTrigger => _parts.Count(part => part.Aims) == 2
        || _parts is [{ Verb: "change", Source: true }, { Verb: "scry" or "gain" }]
        or [{ Verb: "bounce" }, { Verb: "scry" }]
        or [{ Verb: "create" }, { Verb: "change", AGroup: true }];

    internal bool AimsAtAnArtifact => _parts.Any(part => part.Aims
        && part.Who.Contains("target artifact you control", StringComparison.Ordinal));

    private static Part? ReadPart(string printed)
    {
        if (printed.Length == 0) return null;
        var words = char.ToLowerInvariant(printed[0]) + printed[1..];
        string Word(Match match, string group) => match.Groups[group].Value;
        if (Strength().Match(printed) is { Success: true } change && KnownSubject(Word(change, "who")))
            return new("change", Normalize(Word(change, "who")), Power: Number(Word(change, "power")),
                Toughness: Number(Word(change, "toughness")), Detail: Word(change, "keyword"));
        if (BoardVerb().Match(words) is { Success: true } board && KnownSubject(Word(board, "who")))
        {
            var who = Word(board, "who");
            var destination = Word(board, "destination");
            var verb = destination.Length == 0 ? Word(board, "verb") : who.EndsWith(" from your graveyard", StringComparison.Ordinal)
                ? "return" : who.StartsWith("this ", StringComparison.Ordinal) ? "return-self" : "bounce";
            return new(verb, who, Detail: destination);
        }
        if (Mark().Match(words) is { Success: true } mark && KnownSubject(Word(mark, "who")))
            return new(mark.Groups["counter"].Success ? "mark" : "damage", Word(mark, "who"),
                Number(Word(mark, "count")), Detail: Word(mark, "counter"));
        if (Skip().Match(words) is { Success: true } skip)
            return new("skip", Count: Word(skip, "count") == "five" ? 5 : Math.Max(1, Number(Word(skip, "count"))));
        if (SeatVerb().Match(words) is { Success: true } seat)
            return new(seat.Groups["verb"].Success ? Word(seat, "verb")
                : Word(seat, "who") == "each opponent" ? "lose" : "draw", Word(seat, "who"), Number(Word(seat, "count")));
        if (words is "proliferate" or "populate") return new(words, Count: 1);
        if (words == "the Ring tempts you") return new("tempt", Count: 1);
        if (Amass().Match(words) is { Success: true } amass)
            return new("amass", Count: Number(Word(amass, "count")), Detail: Word(amass, "kind"));
        if (words is "investigate" or "investigate twice" or "investigate three times")
            return new("investigate", Count: words == "investigate" ? 1 : words == "investigate twice" ? 2 : 3);
        const string connives = " connives";
        if (words.EndsWith(connives, StringComparison.Ordinal) && words[..^connives.Length] is var subject
            && KnownSubject(subject))
            return new("connive", subject, 1);
        if (QuotedTokenEvidence.Read(words) is { } quoted)
            return new("create", Count: quoted.Token.Count, Quoted: quoted);
        if (TokenWords.Of(char.ToUpperInvariant(printed[0]) + printed[1..]) is { } tokens)
            return new("create", Count: tokens.Count, Tokens: tokens);
        return words == "create a food token" || printed.EndsWith(" Food token", StringComparison.Ordinal)
            ? new("create", Count: 1, Detail: "Food Token") : null;
    }

    private static bool IsAction(string verb) => verb is "proliferate" or "populate" or "amass" or "investigate" or "surveil" or "connive";

    private static bool KnownSubject(string who) => who == "you" || Target().IsMatch(Normalize(who)) || Group().IsMatch(Normalize(who))
        || Normalize(who) is "this creature" or "this artifact" or "~";

    private static string Normalize(string who) => who.StartsWith("Target ", StringComparison.Ordinal)
        || who.StartsWith("Up to ", StringComparison.Ordinal) || who.StartsWith("Another ", StringComparison.Ordinal)
        || who.StartsWith("This ", StringComparison.Ordinal) || who.StartsWith("Creatures ", StringComparison.Ordinal)
        || who.StartsWith("Attacking ", StringComparison.Ordinal)
        ? char.ToLowerInvariant(who[0]) + who[1..] : who;

    private static int Number(string text) => text switch
    {
        "" => 0, "a" or "one" => 1, "two" => 2, "three" => 3, "four" => 4,
        _ => int.Parse(text, CultureInfo.InvariantCulture),
    };

    private static Permanent Creature(TestGame game, Player player, CardSubtype? subtype = null) =>
        (Permanent)game.Place(player, DefinitionBuild.Build(CardDefinition.Creature("Board witness", "{4}", 20, 20)
            .WithSubtypes(subtype is { } type ? [type] : []).Build(), player));

    internal sealed record Scene(Action Queue, Action Check);

    internal async Task<Scene> Arrange(TestGame game, Player you, Func<ICard?> source, bool doubled = false)
    {
        var foe = game.Players.Last(seat => seat != you);
        var board = new Dictionary<Part, Permanent[]>(ReferenceEqualityComparer.Instance);
        var aimed = new Dictionary<Part, object[]>(ReferenceEqualityComparer.Instance);
        // Creatures of each group and creatures just outside it: an opponent's, one that isn't attacking, one of another type.
        var witnesses = new List<Permanent>();
        foreach (var part in _parts.Where(part => part.AGroup))
        {
            var noun = part.Who.Split(' ')[0];
            var subtype = noun is "all" or "creatures" or "attacking" ? null : PluralSubtype(noun);
            var own = Creature(game, you, subtype);
            var opposing = Creature(game, foe, subtype);
            witnesses.AddRange([own, opposing]);
            if (subtype is not null) witnesses.Add(Creature(game, you));
            if (part.Who == "attacking creatures")
            {
                game.SetTurn(foe, StepStateType.DeclareBlockers);
                game.Game.BeginCombat(foe).DeclareAttackers([new(opposing, you)]);
                board[part] = [opposing];
            }
        }
        if (_parts.Any(part => part is { AGroup: true, Verb: "untap" }))
            foreach (var creature in witnesses) creature.Tap();

        var connives = _parts.Any(part => part.Verb == "connive");
        if (connives) game.Place(foe, "Island", ZoneType.Library);
        foreach (var part in _parts.Where(part => part.Aims))
        {
            object[] Picks() => [.. Enumerable.Range(0, part.Picks).Select(_ => Pick(part))];
            object Pick(Part step)
            {
                if (step.Who is "target player" or "any target") return step.Verb == "damage" || connives ? foe : you;
                if (step.Who is "target opponent or planeswalker" or "target opponent") return foe;
                var side = step.Graveyard || step.Who.Contains(" you control", StringComparison.Ordinal) ? you : foe;
                if (step.Graveyard)
                {
                    var name = step.Who switch
                    {
                        var words when words.Contains("target instant", StringComparison.Ordinal) => "Lightning Bolt",
                        var words when words.Contains("target sorcery", StringComparison.Ordinal) => "Divination",
                        var words when words.Contains("target multicolored", StringComparison.Ordinal) => "Bloodbraid Elf",
                        var words when words.Contains("target artifact", StringComparison.Ordinal)
                            || words.Contains("target noncreature permanent", StringComparison.Ordinal) => "Ornithopter",
                        var words when words.Contains("target land card", StringComparison.Ordinal) => "Forest",
                        _ => "Hill Giant",
                    };
                    return game.Place(side, name, ZoneType.Graveyard);
                }
                if (step.Who.Contains("target land", StringComparison.Ordinal)) return game.Place(side, "Forest");
                if (step.Who.Contains("target artifact", StringComparison.Ordinal)) return game.Place(side, "Ornithopter");
                if (step.Who.Contains("target Zombie", StringComparison.Ordinal)) return Creature(game, side, CardSubtype.Zombie);
                if (step.Who == "target creature with power 2 or less") return game.Place(side, "Grizzly Bears");
                var creature = Creature(game, side);
                if (step.Who.EndsWith(" that's attacking alone", StringComparison.Ordinal))
                {
                    game.SetTurn(you, StepStateType.DeclareBlockers);
                    game.Game.BeginCombat(you).DeclareAttackers([new(creature, foe)]);
                }
                return creature;
            }

            if (part.Verb == "counter")
            {
                game.SetTurn(foe);
                var spell = game.Place(foe, "Grizzly Bears", ZoneType.Hand);
                game.AddMana(foe, "GG");
                Assert.True(await game.CastAsync(foe, spell));
                aimed[part] = [Assert.Single(game.Services.Stack.GetAll())];
            }
            else aimed[part] = Picks();
        }

        var proliferates = _parts.Any(part => part.Verb == "proliferate");
        if (proliferates) foe.AddPoisonCounters(1);
        var populates = _parts.Any(part => part.Verb == "populate");
        var seed = populates && !_parts.Any(part => part is { Verb: "create", Tokens: not null })
            ? TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 3, [CardSubtype.Bear]), you, game.Services.Zones) : null;
        var moves = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var skippedBefore = game.Services.ExtraTurns.SkipsScheduledFor(you);
        var damage = game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        var paidLife = game.Record<LifeChangedEvent>();
        var looks = game.Record<KeywordActionEvent>();
        var temptations = game.Record<RingTemptedEvent>();
        var counters = game.Record<CounterAddedEvent>();
        var requests = game.Script(you).TargetRequestsSeen;
        var startingCount = requests.Count;
        var checkOrder = WatchOrder(game, you, source, aimed, witnesses);

        var conniveDiscard = connives ? game.Place(you, "Grizzly Bears", ZoneType.Hand) : null;
        var discard = _parts.Any(part => part.Verb == "discard")
            ? aimed.Values.SelectMany(picks => picks).OfType<ICard>().FirstOrDefault()
                ?? game.Place(you, "Island", ZoneType.Hand) : null;
        return new Scene(Queue, Check);

        void Queue()
        {
            foreach (var picks in aimed.Values)
                game.Script(you).QueueTargetChoice(request =>
                {
                    var legal = picks.Where(request.LegalCandidates.Contains).Take(request.MaxTargets).ToArray();
                    return legal.Length >= request.MinTargets ? legal : request.LegalCandidates.Take(request.MinTargets).ToArray();
                });
            foreach (var (part, picks) in aimed)
                if (part.Verb == "you may tap or untap")
                    game.Script(you).QueueChoice(options =>
                    {
                        var name = ((Permanent)Assert.Single(picks)).IsTapped ? "Untap" : "Tap";
                        return [options.FirstOrDefault(option => Equals(option, name)) ?? "Do nothing"];
                    });
            if (discard is not null) game.Script(you).QueueFromHand(discard);
            if (conniveDiscard is not null) game.Script(you).QueueFromHand(conniveDiscard);
            if (proliferates) game.Script(you).QueueChoice(options => [Assert.Single(options, pick => ReferenceEquals(pick, foe))]);
            if (populates) game.Script(you).QueueChoice(options => [Assert.Single(options)]);
        }

        void Check()
        {
            Assert.Equal(aimed.Count, requests.Count - startingCount);
            foreach (var ((part, picks), request) in aimed.Zip(requests.Skip(startingCount)))
            {
                Assert.Equal(part.Picks, request.MaxTargets);
                Assert.Equal(!part.Who.StartsWith("up to ", StringComparison.Ordinal) ? part.Picks : 0, request.MinTargets);
                Assert.All(picks, pick => Assert.Contains(pick, request.LegalCandidates));
                if (part.Who.Contains("target artifact you control", StringComparison.Ordinal)
                    && source() is Permanent { IsPresentOnBattlefield: true } artifact && artifact.HasType(CardType.Artifact))
                    Assert.Equal(!part.Who.Contains("other target", StringComparison.Ordinal),
                        request.LegalCandidates.Contains(artifact));
            }

            checkOrder();
            foreach (var part in _parts)
                if (part.AGroup && !board.ContainsKey(part))
                    board[part] = [.. you.Zones.Battlefield.CardsView.OfType<Permanent>()
                        .Where(permanent => permanent.IsEffectivelyCreature() && MatchesGroup(permanent, part.Who))];
            Permanent[] Subjects(Part part) => part.AGroup ? board[part]
                : part.Source && source() is Permanent self ? [self] : [.. aimed.GetValueOrDefault(part, []).OfType<Permanent>()];

            foreach (var witness in witnesses)
            {
                var changes = _parts.Where(change => change.Verb == "change" && Subjects(change).Contains(witness)).ToArray();
                Assert.Equal(((Creature)witness).BasePower + changes.Sum(change => change.Power), witness.GetEffectivePower());
                Assert.Equal(((Creature)witness).BaseToughness + changes.Sum(change => change.Toughness), witness.GetEffectiveToughness());
                foreach (var keyword in _parts.Where(part => part.AGroup).SelectMany(Keywords).Except(changes.SelectMany(Keywords)))
                    Assert.False(witness.HasEffectiveKeyword(keyword), keyword);
                if (_parts.FirstOrDefault(part => part is { AGroup: true, Verb: "untap" }) is { } untap)
                    Assert.Equal(!Subjects(untap).Contains(witness), witness.IsTapped);
            }

            foreach (var part in _parts)
            {
                if (part.Source && source() is null) continue;
                var picks = aimed.GetValueOrDefault(part, []);
                var subjects = Subjects(part);
                switch (part.Verb)
                {
                    case "change":
                        Assert.NotEmpty(subjects);
                        foreach (var subject in subjects)
                        {
                            var changes = _parts.Where(change => change.Verb == "change" && Subjects(change).Contains(subject)).ToArray();
                            Assert.Equal(((Creature)subject).BasePower + changes.Sum(change => change.Power), subject.GetEffectivePower());
                            Assert.Equal(((Creature)subject).BaseToughness + changes.Sum(change => change.Toughness), subject.GetEffectiveToughness());
                            foreach (var keyword in Keywords(part))
                                Assert.True(subject.HasEffectiveKeyword(keyword), keyword);
                        }
                        break;
                    case "return":
                    case "return-self":
                    case "bounce":
                    case "destroy":
                    case "exile":
                    case "discard":
                        var destination = part.Verb == "exile" ? ZoneType.Exile : part.Verb is "destroy" or "discard"
                            ? ZoneType.Graveyard : part.Detail.StartsWith("the battlefield", StringComparison.Ordinal)
                                ? ZoneType.Battlefield : ZoneType.Hand;
                        if (part.Verb == "discard") Assert.Single(moves, move => move.FromZone == ZoneType.Hand
                            && move.ToZone == ZoneType.Graveyard && move.Card.Owner == you);
                        else foreach (var card in part.Source ? [source()!] : picks.Cast<ICard>())
                        {
                            Assert.Contains(moves, move => move.Card == card && move.ToZone == destination);
                            if (part.Detail.EndsWith(" tapped", StringComparison.Ordinal)) Assert.True(((Permanent)card).IsTapped);
                        }
                        break;
                    case "counter":
                        var countered = Assert.IsAssignableFrom<Majik.Core.Spells.ISpell>(Assert.Single(picks));
                        Assert.Contains(moves, move => move.Card == countered.Card && move.FromZone == ZoneType.Stack
                            && move.ToZone == ZoneType.Graveyard);
                        break;
                    case "can't block":
                        Assert.All(subjects, subject => Assert.True(game.Services.Effects.HasRestriction(subject, CombatRestriction.CannotBlock)));
                        break;
                    case "you may tap or untap":
                    case "tap":
                    case "untap":
                        Assert.All(subjects, subject => Assert.Equal(part.Verb != "untap", subject.IsTapped));
                        break;
                    case "mark":
                        var kind = part.Detail == "+1/+1" ? CounterType.PlusOnePlusOne : CounterType.MinusOneMinusOne;
                        Assert.All(subjects, subject => Assert.Equal(part.Count * (doubled && subject.Controller == you ? 2 : 1),
                            counters.Where(add => add.Target == subject && add.CounterType == kind).Sum(add => add.Amount)));
                        break;
                    case "damage":
                        Assert.All(part.Who == "you" ? [you] : picks, pick => Assert.Contains(damage, hit => hit.Amount == part.Count
                            && (ReferenceEquals(hit.TargetCard, pick) || ReferenceEquals(hit.TargetPlayer, pick))));
                        break;
                    case "skip":
                        Assert.Equal(skippedBefore + part.Count, game.Services.ExtraTurns.SkipsScheduledFor(you));
                        break;
                    case "draw":
                        Assert.Equal(part.Count, draws.Count(draw => draw.Player == (picks.FirstOrDefault() as Player ?? you)));
                        break;
                    case "gain":
                    case "lose":
                        IEnumerable<Player> seats = part.Verb == "gain" ? [you] : game.Players.Where(seat => seat != you);
                        foreach (var seat in seats)
                            Assert.Contains(paidLife, life => life.Player == seat
                                && life.NewLife - life.PreviousLife == (part.Verb == "gain" ? part.Count : -part.Count));
                        break;
                    case "scry":
                    case "surveil":
                        Assert.Single(looks, look => look.Player == you && look.Amount == part.Count
                            && look.Action == part.Verb);
                        break;
                    case "proliferate":
                        Assert.Single(looks, look => look.Player == you && look.Action == KeywordActionFamilies.Proliferate);
                        Assert.Equal(2, foe.PoisonCounters);
                        break;
                    case "amass":
                        var amass = Assert.Single(looks, look => look.Player == you && look.Action == KeywordActionFamilies.Amass);
                        var army = Assert.IsAssignableFrom<Permanent>(Assert.Single(amass.Objects));
                        Assert.True(army.HasSubtype(CardSubtype.Army));
                        Assert.True(army.HasSubtype(Enum.Parse<CardSubtype>(part.Detail.TrimEnd('s'), ignoreCase: true)));
                        Assert.Equal(part.Count, army.Counters.Count(CounterType.PlusOnePlusOne));
                        break;
                    case "tempt":
                        // CR 701.54a–d: you are tempted once, and one of your creatures is your Ring-bearer.
                        var temptation = Assert.Single(temptations);
                        Assert.Same(you, temptation.Player);
                        var bearer = Assert.IsAssignableFrom<Permanent>(temptation.Chosen);
                        Assert.Same(you, bearer.Controller);
                        Assert.Same(bearer, you.Ring?.RingBearer);
                        break;
                    case "populate":
                        var populated = Assert.Single(looks, look => look.Player == you && look.Action == KeywordActionFamilies.Populate);
                        var copy = Assert.IsAssignableFrom<Permanent>(Assert.Single(populated.Objects));
                        var original = seed ?? Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card != copy);
                        Assert.True(copy.IsToken);
                        Assert.Equal(original.Name, copy.Name);
                        Assert.Equal(original.GetEffectivePower(), copy.GetEffectivePower());
                        Assert.Equal(original.GetEffectiveToughness(), copy.GetEffectiveToughness());
                        foreach (var keyword in new[] { "Flying", "Trample" })
                            Assert.Equal(original.HasEffectiveKeyword(keyword), copy.HasEffectiveKeyword(keyword));
                        break;
                    case "connive":
                        var connived = Assert.Single(looks, look => look.Player == you && look.Action == KeywordActionFamilies.Connive);
                        var connivingCreature = Assert.Single(subjects);
                        Assert.Same(connivingCreature, Assert.Single(connived.Objects));
                        Assert.Equal(1, connived.Amount);
                        Assert.Equal(ZoneType.Graveyard, conniveDiscard!.Zone);
                        Assert.Equal(1, connivingCreature.Counters.Count(CounterType.PlusOnePlusOne));
                        Assert.Single(draws, draw => draw.Player == you);
                        break;
                    case "investigate":
                        var investigated = looks.Where(look => look.Player == you && look.Action == KeywordActionFamilies.Investigate).ToArray();
                        Assert.Equal(part.Count, investigated.Length);
                        Assert.All(investigated, look => Assert.Equal("Clue Token", Assert.Single(look.Objects).Name));
                        Assert.Equal(part.Count, investigated.SelectMany(look => look.Objects).Distinct().Count());
                        break;
                    case "create":
                        var created = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }
                            && move.Card.Owner == you && move.Card != source()).Select(move => (Permanent)move.Card).ToArray();
                        if (populates) created = created.Where(token => !looks.Any(look => look.Action == KeywordActionFamilies.Populate
                            && look.Objects.Contains(token))).ToArray();
                        var expected = part.Count * (doubled ? 2 : 1);
                        if (part.Quoted is { } quote)
                        {
                            quote.Check(you, created, expected);
                            break;
                        }
                        Assert.Equal(expected, created.Length);
                        foreach (var token in created)
                            if (part.Tokens is { } tokenWords) tokenWords.Check(token, part.Verb, entersTapped: doubled);
                            else Assert.Equal(part.Detail, token.Name);
                        break;
                    default:
                        throw new InvalidOperationException(part.Verb);
                }
            }
        }
    }

    // CR 608.2c: a step that publishes an event comes after the event of the step before it. A step that only changes what a
    // permanent is or may do is there already when the next step's event comes, and not yet at the event of the step before it.
    private Action WatchOrder(TestGame game, Player you, Func<ICard?> source, Dictionary<Part, object[]> aimed,
        List<Permanent> witnesses)
    {
        var trace = new List<(int Step, bool?[] Done)>();
        var bus = game.Services.EventBus;
        void Note(Func<Part, bool> made)
        {
            var step = Array.FindIndex(_parts, part => made(part));
            if (step >= 0) trace.Add((step, [.. _parts.Select(Done)]));
        }

        bus.Subscribe<CardMovedEvent>(move => Note(part => part.Verb switch
        {
            "create" => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } && move.Card.Owner == you,
            "discard" => move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Graveyard && move.Card.Owner == you,
            "return-self" => move.Card == source() && move.ToZone == ZoneType.Hand,
            "return" or "bounce" or "destroy" or "exile" => part.Source ? move.Card == source() && move.ToZone == ZoneType.Exile
                : aimed[part].Contains(move.Card),
            "counter" => aimed[part].OfType<Majik.Core.Spells.ISpell>().Any(spell => spell.Card == move.Card),
            _ => false,
        }));
        if (_parts.Any(part => part.Verb == "you may tap or untap"))
            bus.Subscribe<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>(tap =>
                Note(part => part.Verb == "you may tap or untap" && aimed[part].Contains(tap.Permanent)));
        bus.Subscribe<CardDrawnEvent>(_ => Note(part => part.Verb == "draw"));
        bus.Subscribe<Majik.Core.Domain.DomainEvents.DamageDealtEvent>(_ => Note(part => part.Verb == "damage"));
        bus.Subscribe<LifeChangedEvent>(life => Note(part => part.Verb == (life.NewLife > life.PreviousLife ? "gain" : "lose")));
        bus.Subscribe<KeywordActionEvent>(look => Note(part => (IsAction(part.Verb) || part.Verb == "scry")
            && look.Action == part.Verb));
        bus.Subscribe<CounterAddedEvent>(_ => Note(part => part.Verb == "mark"));
        bus.Subscribe<RingTemptedEvent>(_ => Note(part => part.Verb == "tempt"));
        return () =>
        {
            for (var next = 1; next < _parts.Length; next++)
            {
                var (before, after) = (trace.FindIndex(entry => entry.Step == next - 1), trace.FindIndex(entry => entry.Step == next));
                if (before >= 0 && after >= 0) Assert.True(before < after, $"{_parts[next].Verb} before {_parts[next - 1].Verb}");
                else if (after >= 0) Assert.NotEqual(false, trace[after].Done[next - 1]);
                else if (before >= 0) Assert.NotEqual(true, trace[before].Done[next]);
            }
        };

        // Null for a step that publishes an event, or has nothing to change.
        bool? Done(Part part)
        {
            if (part.Verb is not ("change" or "can't block" or "tap" or "untap")) return null;
            var subject = part.AGroup ? witnesses.Find(witness => part.Who == "attacking creatures"
                    ? game.Game.Combat?.IsAttacking(witness) == true : witness.Controller == you && MatchesGroup(witness, part.Who))
                : part.Source ? source() as Permanent : aimed.GetValueOrDefault(part, []).OfType<Permanent>().FirstOrDefault();
            if (subject is not Creature { IsPresentOnBattlefield: true } creature) return null;
            return part.Verb switch
            {
                "can't block" => game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock),
                "tap" => creature.IsTapped,
                "untap" => !creature.IsTapped,
                _ when Keywords(part) is [var keyword, ..] => creature.HasEffectiveKeyword(keyword),
                _ => creature.GetEffectivePower() != creature.BasePower || creature.GetEffectiveToughness() != creature.BaseToughness,
            };
        }
    }

    private static string[] Keywords(Part part) => part.Verb == "change"
        ? part.Detail.Split([", and ", ", ", " and "], StringSplitOptions.RemoveEmptyEntries) : [];

    private static bool MatchesGroup(Permanent permanent, string group)
    {
        var noun = group.Split(' ')[0];
        return noun is "all" or "creatures" || PluralSubtype(noun) is { } subtype && permanent.HasSubtype(subtype);
    }

    private static CardSubtype? PluralSubtype(string noun) => Enum.TryParse<CardSubtype>(noun, out var subtype)
        || Enum.TryParse(noun.TrimEnd('s'), out subtype) ? subtype : null;
}
