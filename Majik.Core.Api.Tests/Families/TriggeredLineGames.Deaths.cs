using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of "Whenever [permanent] dies", "... is put into a graveyard from the battlefield", "... leaves the
/// battlefield", "Whenever one or more [permanents] die" and "When enchanted creature dies": the permanents of a mixed board
/// leave, and the printed words say which departures the ability triggers on and what it then does (CR 603.2c, 603.6c,
/// 603.10a, 700.4). The words are asked of each permanent as it stands before it leaves.</summary>
internal static partial class TriggeredLineGames
{
    internal const string DepartureHead = @"(?:When|Whenever) (?<many>one or more )?(?<subject>.+?) (?<verb>dies|die"
        + @"|dies or is put into exile|(?:is|are) put into (?:a|your|an opponent's|a player's) graveyard(?: from the battlefield)?"
        + @"|(?:is|are) exiled from the battlefield|leaves? the battlefield(?: without dying)?)";

    [GeneratedRegex("^" + DepartureHead + "$")]
    private static partial Regex DepartureWords();

    [GeneratedRegex(@"\bwith toughness (?<n>\d+) or (?<way>greater|less)\b")]
    private static partial Regex Toughened();

    private static (bool Many, string Subject, string Verb) Departing(string trigger)
    {
        var m = DepartureWords().Match(trigger);
        m.Success.Should().BeTrue($"'{trigger}' is a departure");
        return (m.Groups["many"].Success, m.Groups["subject"].Value, m.Groups["verb"].Value);
    }

    internal static bool IsWatchedDeparture(string trigger) => DepartureWords().Match(trigger) is { Success: true } match
        && match.Groups["subject"].Value != "~";

    internal static bool NamesDestination(string trigger, ZoneType zone)
    {
        var verb = Departing(trigger).Verb;
        return verb switch
        {
            "dies or is put into exile" => zone is ZoneType.Graveyard or ZoneType.Exile,
            "is exiled from the battlefield" or "are exiled from the battlefield" => zone == ZoneType.Exile,
            _ when verb.EndsWith("without dying", StringComparison.Ordinal) => zone != ZoneType.Graveyard,
            _ when verb.StartsWith("leave", StringComparison.Ordinal) => true,
            _ => zone == ZoneType.Graveyard,
        };
    }

    internal static ZoneType NamedDestination(string trigger) => NamesDestination(trigger, ZoneType.Graveyard)
        ? ZoneType.Graveyard : ZoneType.Exile;

    internal static bool NamesAHost(string trigger) =>
        DepartureWords().Match(trigger) is { Success: true } m && IsHost(m.Groups["subject"].Value);

    /// <summary>Whether the printed words name this permanent's departure, asked while it is on the battlefield.</summary>
    internal static bool DiesNamed(string trigger, Permanent victim, Permanent source, Player you)
    {
        var (_, subject, verb) = Departing(trigger);
        if (verb.Contains("your graveyard", StringComparison.Ordinal) && victim.Owner != you
            || verb.Contains("an opponent's graveyard", StringComparison.Ordinal) && victim.Owner == you) return false;
        if (IsHost(subject)) return ReferenceEquals(source.AttachedTo, victim);
        if (subject.StartsWith("~ or ", StringComparison.Ordinal))
        {
            if (ReferenceEquals(victim, source)) return true;
            subject = subject["~ or ".Length..];
        }

        var ok = true;
        bool Take(string words)
        {
            var found = Regex.IsMatch(subject, words);
            if (found) subject = Regex.Replace(subject, words, "").Replace("  ", " ").Trim();
            return found;
        }

        if (Take(@"\ban opponent controls\b")) ok &= !ReferenceEquals(victim.Controller, you);
        if (Take(@"\bnontoken\b")) ok &= !victim.IsToken;
        if (Take(@"\btokens?\b")) ok &= victim.IsToken;
        if (Take(@"\bcreature or planeswalker\b")) ok &= victim.HasType(CardType.Creature) || victim.HasType(CardType.Planeswalker);
        if (Take(@"\bcreature or artifact\b")) ok &= victim.HasType(CardType.Creature) || victim.HasType(CardType.Artifact);
        if (Take(@"\bartifact or enchantment\b")) ok &= victim.HasType(CardType.Artifact) || victim.HasType(CardType.Enchantment);
        if (Take(@"\bartifacts?\b(?! creature)")) ok &= victim.HasType(CardType.Artifact);
        if (Take(@"\benchantments?\b")) ok &= victim.HasType(CardType.Enchantment);
        if (Take(@"\bmodified\b")) ok &= victim.Counters.All.Any(pair => pair.Value > 0)
            || victim.Attachments.Any(a => a.HasSubtype(CardSubtype.Equipment) || a.Controller == victim.Controller);
        if (Take(@"\bequipped\b")) ok &= victim.Attachments.Any(a => a.HasSubtype(CardSubtype.Equipment));
        if (Take(@"\bwith shadow\b")) ok &= victim.HasEffectiveKeyword("Shadow");
        if (Take(@"\bwith defender\b")) ok &= victim.HasEffectiveKeyword("Defender");
        if (Take(@"\bwith deathtouch\b")) ok &= victim.HasEffectiveKeyword("Deathtouch");
        if (Take(@"\battacking\b")) ok &= victim.IsAttacking();
        if (Toughened().Match(subject) is { Success: true } bound)
        {
            var n = int.Parse(bound.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            ok &= victim.HasType(CardType.Creature) && (bound.Groups["way"].Value == "greater"
                ? victim.GetEffectiveToughness() >= n : victim.GetEffectiveToughness() <= n);
            Take(@"\bwith toughness \d+ or (greater|less)\b");
        }

        subject = Regex.Replace(subject, @"^an?\b", "").Trim();
        return ok && Picks(subject, victim, source, you, []);
    }

    /// <summary>The permanents that leave: the mixed board of each player, a token of each, and one for each word the line
    /// names that the board lacks.</summary>
    private static List<Permanent> Victims(TestGame game, TriggeredWords words, Player you)
    {
        var victims = new List<Permanent>();
        var subject = Departing(words.Trigger).Subject;
        foreach (var player in game.Players)
        {
            var theirs = Board.Fill(game, player);
            victims.AddRange(theirs);
            using (game.Game.EnterScope())
                victims.AddRange(TokenFactory.CreateCopies(theirs[3], player,
                    subject.Contains("creature token", StringComparison.Ordinal) ? 2 : 1, game.Services.Zones));
            // "Nontoken creature ... with a +1/+1 counter": a token that has one is missed by that word alone.
            if (words.Trigger.Contains("+1/+1 counter", StringComparison.Ordinal))
            {
                using var scope = game.Game.EnterScope();
                var countered = TokenFactory.CreateCopies(theirs[3], player, 1, game.Services.Zones).Single();
                countered.Counters.Add(CounterType.PlusOnePlusOne, 1);
                victims.Add(countered);
            }
            foreach (Match word in Regex.Matches(subject, @"\b[A-Z]\w+\b"))
                if (Enum.TryParse<CardSubtype>(word.Value, out var subtype))
                {
                    var fixture = Fixture(game, player, subtype);
                    victims.Add(fixture);
                    // "Nontoken": a token of the named subtype is missed by that word alone (CR 111.1).
                    if (subject.Contains("token", StringComparison.Ordinal))
                    {
                        using var scope = game.Game.EnterScope();
                        victims.AddRange(TokenFactory.CreateCopies(fixture, player, 1, game.Services.Zones));
                    }
                }
            if (subject.Contains("artifact", StringComparison.Ordinal) || subject.Contains("permanent", StringComparison.Ordinal))
                victims.Add((Permanent)game.Place(player, "Sol Ring"));
            if (subject.Contains("artifact creature", StringComparison.Ordinal))
                victims.AddRange(new[] { "Ornithopter", "Memnite" }.Select(name => (Permanent)game.Place(player, name)));
            if (subject.Contains("with defender", StringComparison.Ordinal))
                victims.Add((Permanent)game.Place(player, "Wall of Omens"));
            if (subject.Contains("with deathtouch", StringComparison.Ordinal))
                victims.Add((Permanent)game.Place(player, "Typhoid Rats"));
            if (subject.Contains("shadow", StringComparison.Ordinal) || subject.Contains("equipped", StringComparison.Ordinal))
            {
                using var scope = game.Game.EnterScope();
                if (subject.Contains("shadow", StringComparison.Ordinal)) EffectDef.GrantKeywords.GrantTo(theirs[3], "Shadow");
                if (subject.Contains("equipped", StringComparison.Ordinal))
                    ((Permanent)game.Place(player, "Bonesplitter")).AttachTo(theirs[3]);
            }
            if (subject.Contains("planeswalker", StringComparison.Ordinal))
            {
                var walker = (Permanent)game.Place(player, "Chandra Nalaar");
                using var scope = game.Game.EnterScope();
                walker.Counters.Add(CounterType.Loyalty, 6);
                victims.Add(walker);
            }
        }

        if (subject.Contains("attacking ", StringComparison.Ordinal))
        {
            var attackers = victims.Where(p => p.Controller == you && p.HasType(CardType.Creature)).Take(3).ToArray();
            LiveAttack.Declare(you, game.Players.First(seat => seat != you), attackers);
        }

        return victims;
    }

    private static Permanent Twin(TestGame game, Permanent original)
    {
        var twin = (Permanent)game.Place(original.Controller!, original.Name);
        using var scope = game.Game.EnterScope();
        var counters = original.Counters.Count(CounterType.PlusOnePlusOne);
        if (counters > 0) twin.Counters.Add(CounterType.PlusOnePlusOne, counters);
        twin.ClearSummoningSickness();
        return twin;
    }

    private static Permanent Fixture(TestGame game, Player player, CardSubtype subtype)
    {
        var definition = CardDefinition.Creature("Fixture " + subtype, "", 2, 2).WithSubtypes(subtype);
        var card = (Permanent)game.Place(player, (Card)DefinitionBuild.Build(definition.Build(), player));
        card.ClearSummoningSickness();
        return card;
    }

    /// <summary>A permanent on a mixed board whose departure the words name; the source stays. An attachment is joined to
    /// it.</summary>
    internal static Permanent ANamedVictim(TestGame game, TriggeredWords words, Player you, Permanent source)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 10; i++) game.Place(player, Land, ZoneType.Library);
        var victims = Victims(game, words, you);
        return NamesAHost(words.Trigger)
            ? PutDepartureHost(game, HostOwner(game, you, words), source, words.Trigger)
            : victims.First(victim => DiesNamed(words.Trigger, victim, source, you));
    }

    private static Player HostOwner(TestGame game, Player you, TriggeredWords words) => words.Own is DepartureInstructionGame
        ? game.Players.First(seat => seat != you) : you;

    private static Permanent PutDepartureHost(TestGame game, Player you, Permanent source, string trigger)
    {
        // CR 704.5f: the host must survive the Aura's static reduction until the departure this game chooses.
        var host = (Permanent)game.Place(you, Departing(trigger).Subject == "enchanted artifact"
            ? "Sol Ring" : StaticBonusLinesInAGameTests.Host);
        source.AttachTo(host);
        if (host.HasType(CardType.Creature)) host.GetEffectiveToughness().Should().BePositive();
        return host;
    }

    private static readonly ZoneType[] Elsewhere = [ZoneType.Graveyard, ZoneType.Exile, ZoneType.Hand, ZoneType.Library];

    private static void Depart(TestGame game, IReadOnlyList<ZoneMove> moves)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. moves]);
    }

    /// <summary>The permanents leave and the ability resolves after each departure the words name; no other departure changes
    /// anything. Words about "one or more" get the permanents they do not name together, then all but one of those they do
    /// together, then the last; any other words get one at a time, and a creature's "dies" one that is exiled instead.</summary>
    public static async Task PlayDeaths(TestGame game, Player you, TriggeredWords words, Permanent source)
    {
        EventCounterGames.ArrangeGroup(game, you, words);
        foreach (var player in game.Players)
            for (var i = 0; i < 60; i++) game.Place(player, Land, ZoneType.Library);
        var paidSelfReturn = words is { Pays: not null, Returns: true, Subject: "~" };
        if (words.Pays is { } price) Fund(game, you, price, queueAnswers: !paidSelfReturn);
        if (words.TapsToPay is { } tap) FundTaps(game, you, tap.Count, tap.Noun);
        if (words.SacrificesToPay is { } sacrifice) FundSacrifice(game, you, sacrifice);
        var payments = new List<(Player Payer, bool Accepted)>();
        if (paidSelfReturn)
            game.Services.Decisions.Decided += entry =>
            {
                if (entry is { Decision: YesNo { Offer: not null } question, Answer: bool accepted })
                    payments.Add((question.For, accepted));
            };
        if (Departing(words.Trigger).Subject.Contains("with deathtouch", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            EffectDef.GrantKeywords.GrantTo(source, "Deathtouch");
        }
        var victims = Victims(game, words, you);
        if (words.If is not null) TriggeredIfWitness.Arrange(game, you, words, source);
        words.Own?.Arrange(game, you, words, () => source);
        // A line that takes life fires once for each of many departures: no seat may run out (CR 704.5a).
        if (words.Loses + words.Damage + words.YouLose > 0 || words.Dealt is not null
            || words.Own is DepartureInstructionGame || words.Own is JoinedSeatChangesEffectGame
                && JoinedInstructionObservation.Read(words.OwnWords!) is { ReducesLife: true })
            foreach (var player in game.Players) player.GainLife(200);
        var (many, _, _) = Departing(words.Trigger);
        var destinations = Elsewhere.Where(zone => NamesDestination(words.Trigger, zone)).ToArray();
        var fired = 0;
        if (NamesAHost(words.Trigger))
            victims.Add(PutDepartureHost(game, HostOwner(game, you, words), source, words.Trigger));
        else if (!many)
            victims.Add(source);

        var groups = new List<(List<ZoneMove> Moves, bool Named)>();
        // CR 111.7, 700.4: a token can die. Test the matching token while the watcher is still in play, before an
        // accepted instruction can remove it.
        if (words.Trigger.Contains("nontoken ", StringComparison.Ordinal))
        {
            var withoutNontoken = words.Trigger.Replace("nontoken ", "", StringComparison.Ordinal);
            var token = victims.Find(v => v.IsToken && DiesNamed(withoutNontoken, v, source, you));
            if (token is not null)
                victims.Remove(token);
            else
            {
                var witness = victims.First(v => !ReferenceEquals(v, source) && DiesNamed(words.Trigger, v, source, you));
                using var scope = game.Game.EnterScope();
                token = TokenFactory.CreateCopies(witness, witness.Controller!, 1, game.Services.Zones).Single();
                foreach (var (counter, count) in witness.Counters.All) token.Counters.Add(counter, count);
                DiesNamed(withoutNontoken, token, source, you).Should().BeTrue("the token matches the rest of the trigger");
            }
            groups.Add(([new ZoneMove(token, NamedDestination(words.Trigger))], false));
        }
        // The hand/library snapshot precedes state-based actions. Send tokens to zones where they won't affect the hand.
        var tokenDestinations = destinations.Where(zone => zone is not (ZoneType.Hand or ZoneType.Library)).ToArray();
        ZoneMove Move(Permanent victim, int i)
        {
            var places = victim.IsToken ? tokenDestinations : destinations;
            return new(victim, places[i % places.Length]);
        }
        if (many)
        {
            var named = victims.Where(v => DiesNamed(words.Trigger, v, source, you)).ToList();
            named.Should().HaveCountGreaterThan(2, words.Trigger);
            var others = victims.Except(named).Select(Move).ToList();
            if (others.Count > 0) groups.Add((others, false));
            if (Departing(words.Trigger).Verb.EndsWith("without dying", StringComparison.Ordinal))
            {
                groups.Add(([new ZoneMove(named[0], ZoneType.Graveyard)], false));
                named.RemoveAt(0);
            }
            groups.Add(([.. named.SkipLast(1).Select(Move)], true));
            groups.Add(([Move(named[^1], 0)], true));
            // The source last: "other" leaves it out, "one or more creatures" does not.
            groups.Add(([Move(source, 0)], DiesNamed(words.Trigger, source, source, you)));
        }
        else
        {
            // CR 700.4: exiled, it did not die and was put into no graveyard.
            if (Elsewhere.Except(destinations).Select(zone => (ZoneType?)zone).FirstOrDefault() is { } wrong)
            {
                var spared = victims.First(v => !ReferenceEquals(v, source) && !ReferenceEquals(source.AttachedTo, v)
                    && (NamesAHost(words.Trigger) || DiesNamed(words.Trigger, v, source, you)));
                // A second one like it, when it is the only permanent the words name.
                if (!NamesAHost(words.Trigger) && victims.Count(v => DiesNamed(words.Trigger, v, source, you)) == 1)
                    spared = Twin(game, spared);
                else victims.Remove(spared);
                groups.Add(([new ZoneMove(spared, wrong)], false));
            }

            groups.AddRange(victims.Select((victim, i) => (new List<ZoneMove> { Move(victim, i) }, false)));
        }

        // A targeted instruction has a legal choice when it goes on the stack (CR 603.3d). Use one board for
        // every departure: a second copy of a legend would meet the legend rule.
        var aimed = words.Own is { Aims: true } || words.Counters > 0 && IsTargeted(words.Subject);
        var board = !aimed ? new Board([], [])
            : new Board(Gallery(game, you), Gallery(game, game.Players.First(seat => seat != you))) { Game = game };
        var targets = aimed ? Chosen(words, board, source, you) : null;

        bool ExpectsFiring(List<ZoneMove> moves, bool named) => many ? named
            : NamesDestination(words.Trigger, moves[0].To)
                && DiesNamed(words.Trigger, (Permanent)moves[0].Card, source, you);

        // Decline until the last eligible departure so the same watcher tests the full board. A returned source is a
        // new object that has lost the old control effect, and a returned token ceases to exist (CR 111.7, 400.7).
        var lastPayment = paidSelfReturn ? groups.FindLastIndex(group =>
            group.Moves.All(move => !ReferenceEquals(move.Card, source)) && ExpectsFiring(group.Moves, group.Named)) : -1;
        if (paidSelfReturn) lastPayment.Should().BeGreaterThanOrEqualTo(0, "a departure lets the watcher pay and return");
        var script = game.Script(you);
        for (var i = 0; i < groups.Count; i++)
        {
            var (moves, named) = groups[i];
            var leaving = moves.Where(move => ((Permanent)move.Card).Zone == ZoneType.Battlefield).ToList();
            if (leaving.Count == 0) continue;
            // Test whether "another"/"other" excludes the source while its turn limit is still unused.
            if (words.OncePerTurn && leaving.Count == 1 && ReferenceEquals(leaving[0].Card, source)
                && (words.Trigger.Contains("another ", StringComparison.Ordinal) || words.Trigger.Contains("other ", StringComparison.Ordinal)))
                game.SetTurn(you, turn: game.Game.TurnNumber + 1);
            var expected = ExpectsFiring(leaving, named) && (!words.OncePerTurn || fired == 0);
            var decline = paidSelfReturn && i != lastPayment;
            var asked = payments.Count;
            var label = $"'{words.Trigger}': {string.Join(", ", leaving.Select(m => $"{((Permanent)m.Card).Name} to {m.To}"))}";
            if (aimed) Target(game, you, words, targets, () => source);
            if (expected && (paidSelfReturn || words.Optional)) script.QueueYesNo(!decline);
            if (words.Dealt is not null) AimDamage(game, you, words, () => source);
            if (words.Own is DepartureInstructionGame departure)
                departure.BeforeMove(game, you, words, leaving.Single(), expected, accepts: fired % 2 == 0);
            if (words.Own is CountedDamageEffectGame damage) damage.MeasureDeparture(game, (Permanent)leaving[0].Card);
            // CR 603.10a: "that player" is whoever controlled the permanent as it left.
            if (words.Dealt is { To: "that player" }) Struck.AddOrUpdate(game, ((Permanent)leaving[0].Card).Controller!);
            Depart(game, leaving);
            game.Services.Triggers.PendingCount.Should().Be(expected ? 1 : 0, label);
            // CR 704.5m: include the Aura's state-based departure in the snapshot before the trigger resolves.
            if (expected && NamesAHost(words.Trigger) && source.GetEffectiveSubtypes().Contains(CardSubtype.Aura))
                game.CheckStateBasedActions();
            var before = Look(game, words, source, you, targets, [], board);
            await game.ResolveAsync();
            var after = Capture(game, words);
            if (paidSelfReturn)
            {
                var offers = payments.Skip(asked);
                if (expected) offers.Should().Equal((you, !decline));
                else offers.Should().BeEmpty(label);
            }
            if (expected)
            {
                fired++;
                Compare(game, you, decline ? words with { Returns = false } : words,
                    decline ? before with { Named = [] } : before, after);
            }
            else
                Compare(game, you, words with
                {
                    Draws = 0, Gains = 0, Loses = 0, YouLose = 0, Damage = 0, Counters = 0, Power = 0, Toughness = 0, Keywords = [], Own = null, Looks = [],
                    Made = words.Made is var (name, _, tapped) ? (name, 0, tapped) : null, Dealt = null,
                    Investigated = words.Investigated is var (clue, _, down) ? (clue, 0, down) : null,
                    Copies = words.Copies is var (_, ofEntrant) ? (0, ofEntrant) : null, Token = words.Token is { } token ? token with { Count = 0 } : null,
                }, before with { Named = [] }, after);
        }

        fired.Should().BeGreaterThan(0, $"some departure on this board is '{words.Trigger}'");
    }
}
