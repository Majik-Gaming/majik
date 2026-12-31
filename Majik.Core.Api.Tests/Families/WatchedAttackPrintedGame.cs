using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the printed watcher with a player, their planeswalker and a different seat as defenders.</summary>
internal static partial class WatchedAttackPrintedGame
{
    private const string TapAndHold = "tap target nonland permanent an opponent controls. That permanent doesn't untap during its controller's next untap step.";
    private const string TapDefenders = "tap target creature defending player controls.";
    private const string OptionalTapDefenders = "you may " + TapDefenders;
    private const string DoubleCounters = "double the number of +1/+1 counters on it.";
    private const string AttackerController = "that creature's controller";
    private const string GainEnergy = "you get {E} .";

    // A printed quantity stays the expected result even when the installed line is mutated.
    [GeneratedRegex(@"\b(\d+) (?:damage|life)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Points();

    [GeneratedRegex(@"gains? (\d+) life", RegexOptions.CultureInvariant)]
    private static partial Regex LifeGain();

    [GeneratedRegex(@"\blife\b", RegexOptions.CultureInvariant)]
    private static partial Regex LifeWord();

    internal static bool Knows(string line)
    {
        var comma = AfterAttack(line);
        if (comma < 0) return false;
        var words = line[(comma + 2)..];
        return words.Contains(" damage ", StringComparison.Ordinal)
            || words.Contains(" counter ", StringComparison.Ordinal)
            || LifeWord().IsMatch(words)
            || MillOf(words) is not null || Bolster(words) is not null || TimedTopPlayObserver.Reads(words)
            || TriggeredCreatureToken.Read(words.TrimEnd('.')) is not null
            || ChangesAttacker(words) || ChangesGroup(words) || LostKeyword(words) is not null
            || words is "you may draw a card." or "draw a card." or "you draw a card." or "investigate."
                or "create a tapped Treasure token." or "create a Treasure token." or "create a Junk token."
                or TapAndHold or TapDefenders or OptionalTapDefenders or DoubleCounters or GainEnergy or "it connives."
            || words.StartsWith("sacrifice ~", StringComparison.Ordinal);
    }

    private static int AfterAttack(string line)
    {
        var attack = line.IndexOf(" attacks", StringComparison.Ordinal);
        return attack < 0 ? -1 : line.IndexOf(", ", attack, StringComparison.Ordinal);
    }

    private static FixedKeywordWords? Bolster(string words) =>
        words.StartsWith("bolster ", StringComparison.Ordinal) &&
        FixedKeywordWords.Read(words.TrimEnd('.')) is { Game: BolsterKeywordGame } action ? action : null;

    // CR 701.39a. Start with a unique minimum, then replay the actual placements in order.
    // A previous firing (including any replacement) can change which creatures are tied.
    private static Action<int> WatchBolster(TestGame game, Player you, FixedKeywordWords action, bool doubled)
    {
        action.Arrange(game, you);
        var check = action.Watch(game, you, null, null);
        var toughness = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(card => card.Controller == you && CurrentCharacteristics.IsCreatureOnBattlefield(card))
            .ToDictionary(card => card, card => card.GetEffectiveToughness());
        var placements = game.Record<CounterAddedEvent>();
        return times =>
        {
            check(times);
            var growth = placements.Where(p => p.CounterType == CounterType.PlusOnePlusOne).ToArray();
            Assert.Equal(times, growth.Length);
            foreach (var placement in growth)
            {
                Assert.Same(you, placement.Controller);
                Assert.Equal(action.Count * (doubled ? 2 : 1), placement.Amount);
                Assert.Equal(toughness.Values.Min(), toughness[placement.Target]);
                toughness[placement.Target] += placement.Amount;
            }
            foreach (var (creature, expected) in toughness)
                Assert.Equal(expected, creature.GetEffectiveToughness());
        };
    }

    private static bool ChangesAttacker(string words) =>
        words.EndsWith(" until end of turn.", StringComparison.Ordinal)
        && (words.StartsWith("it gets ", StringComparison.Ordinal) || words.StartsWith("it gains ", StringComparison.Ordinal)
            || words.StartsWith("that creature gets ", StringComparison.Ordinal)
            || words.StartsWith("that creature gains ", StringComparison.Ordinal));

    private static string? LostKeyword(string words)
    {
        const string prefix = "it loses ";
        const string suffix = " until end of turn.";
        return words.StartsWith(prefix, StringComparison.Ordinal) && words.EndsWith(suffix, StringComparison.Ordinal)
            ? SliceInfo.Sentence(words[prefix.Length..^suffix.Length]) : null;
    }

    private static bool ChangesGroup(string words) => (words.StartsWith("creatures you control get ", StringComparison.Ordinal)
            || words.StartsWith("creatures defending player controls get ", StringComparison.Ordinal))
        && words.EndsWith(" until end of turn.", StringComparison.Ordinal);

    private static MillInstructionGame? MillOf(string words) => words.StartsWith(AttackerController + " mills ", StringComparison.Ordinal)
        ? MillInstructionGame.Read(words[AttackerController.Length..].Trim().TrimEnd('.')) is { } mill
            ? mill with { Subject = AttackerController } : null
        : MillInstructionGame.Read(words.TrimEnd('.'));

    internal static async Task Play(TestGame game, Permanent source, string line, bool sourceLeaves = false,
        bool doubled = false)
    {
        var comma = AfterAttack(line);
        var head = line[..comma];
        if (head.IndexOf(" — ", StringComparison.Ordinal) is >= 0 and var label)
            head = head[(label + 3)..];
        var words = line[(comma + 2)..];
        var you = source.Controller!;
        var foe = game.Players.Last(seat => seat != you);
        var owns = head.Contains("you control", StringComparison.Ordinal) && !head.EndsWith("planeswalker you control", StringComparison.Ordinal);
        var atYou = head.Contains("attacks you", StringComparison.Ordinal);
        var atEnchanted = head.EndsWith("attacks enchanted player", StringComparison.Ordinal);
        var atWalker = head.EndsWith("planeswalker you control", StringComparison.Ordinal);
        var atOpponent = head.Contains("attacks one of your opponents", StringComparison.Ordinal);
        var additionalOpponent = game.Players.FirstOrDefault(seat => seat != you && seat != foe);
        var actor = owns || atOpponent && additionalOpponent is null ? you : foe;
        var defender = actor == you ? foe : atOpponent ? additionalOpponent! : you;
        if (atEnchanted) source.AttachAura(defender);
        var watcher = game.Place(defender, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), defender));
        game.SetTurn(actor, StepStateType.DeclareAttackers);

        var declarations = new List<(Permanent Attacker, object Defender)>();
        var expected = new List<(Permanent Attacker, object Defender)>();
        var witnesses = WatchedCreatureFixtures.For(head);
        var lost = LostKeyword(words);
        AddDefender(defender);
        AddDefender(watcher);
        if (game.Players.FirstOrDefault(seat => seat != actor && seat != defender) is { } another)
            AddDefender(another);
        if (head.Contains("another ", StringComparison.Ordinal) && source.Controller == actor
            && CurrentCharacteristics.IsCreatureOnBattlefield(source))
            declarations.Add((source, defender));

        void AddDefender(object attacked)
        {
            var rightSide = (!atYou || attacked == you || atWalker && attacked == watcher)
                && (!atEnchanted || attacked == defender)
                && (!atOpponent || attacked != you && (attacked is Majik.Core.Players.Player
                    || head.Contains("an opponent controls", StringComparison.Ordinal)));
            foreach (var (body, fits) in witnesses)
            {
                var witness = lost is "Flanking" ? body with { Keyword = lost } : body;
                var declaration = (witness.Place(game, actor), attacked);
                declarations.Add(declaration);
                if (fits && rightSide) expected.Add(declaration);
            }
        }

        var discards = words == "it connives." ? expected.Select(_ => game.Place(you, "Grizzly Bears", Majik.Core.Zones.ZoneType.Hand)).ToArray() : [];
        foreach (var card in discards) game.Script(you).QueueFromHand(card);
        var before = game.Players.ToDictionary(seat => seat, seat => (seat.LifeTotal, seat.Zones.Library.Count));
        var hand = you.Zones.Hand.CardsView.Count;
        var energy = you.EnergyCounters;
        int Tokens(CardSubtype type) => you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card =>
            card.IsToken && card.HasSubtype(type));
        static bool IsTreasure(Permanent card) => card.IsToken && card.HasSubtype(CardSubtype.Treasure);
        var clues = Tokens(CardSubtype.Clue);
        var treasures = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(IsTreasure).ToHashSet();
        var createdCreatures = TriggeredCreatureToken.Read(words.TrimEnd('.'));
        var otherTokens = createdCreatures is null ? [] : you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken).ToHashSet();
        var junk = Tokens(CardSubtype.Junk);
        var hits = game.Record<DamageDealtEvent>();
        var hadKeyword = lost is null ? [] : declarations.Where(pair => pair.Attacker.HasEffectiveKeyword(lost)).ToArray();
        var changes = ChangesAttacker(words) ? declarations.Where(pair => !sourceLeaves || pair.Attacker != source)
            .Select(pair => (pair.Attacker, Check: TurnChangeWords.Of(words).Watch(pair.Attacker))).ToArray() : [];
        var groupChanges = ChangesGroup(words) ? game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(subject => (!sourceLeaves || subject != source) && CurrentCharacteristics.IsCreatureOnBattlefield(subject))
            .Select(subject => (subject.Controller, Check: TurnChangeWords.Of(words).Watch(subject))).ToArray() : [];
        var counters = declarations.Select(pair => pair.Attacker).Append(source).Distinct()
            .ToDictionary(subject => subject, subject => subject.Counters.Count(CounterType.PlusOnePlusOne));
        var held = words == TapAndHold ? TapVictims.Arrange(game, you, head, words[..words.IndexOf('.')], expected.Count + 1,
            chooseFromLegalTargets: true) : [];
        var tapTargets = words is TapDefenders or OptionalTapDefenders
            ? game.Players.ToDictionary(seat => seat, seat => new WatchedCreatureFixtures.Creature().Place(game, seat))
            : null;
        if (tapTargets is not null)
            game.Script(you).OtherTargets = request => request.LegalCandidates.Where(candidate =>
                candidate is Permanent permanent && tapTargets.ContainsValue(permanent)).Take(1).ToArray();
        var mill = MillOf(words);
        var millTarget = mill?.Subject == AttackerController ? actor : foe;
        if (mill?.Targets == true) MillInstructionGame.Aim(game, you);
        if (words.StartsWith("you may ", StringComparison.Ordinal))
            foreach (var _ in expected) game.Script(you).QueueYesNo(true);
        await DefendingPlayerDamageInAGameTests.Declare(game, actor, [.. declarations]);
        await DefendingPlayerDamageInAGameTests.Announce(game, actor);
        Assert.Equal(expected.Count, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == source));
        if (sourceLeaves) game.Leave(source, Majik.Core.Zones.ZoneType.Exile);
        if (Bolster(words) is { } bolster)
        {
            var check = WatchBolster(game, you, bolster, doubled);
            await game.ResolveAsync();
            check(expected.Count);
            return;
        }
        if (TimedTopPlayObserver.Reads(words))
        {
            await new TimedTopPlayObserver(game, you, words).ResolveFirings(expected.Count);
            return;
        }
        await game.ResolveAsync();

        var amount = Points().Match(words) is { Success: true } value
            ? int.Parse(value.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        if (words.Contains(" damage ", StringComparison.Ordinal))
        {
            var eventHits = hits.Where(hit => hit.SourceCard == source).ToList();
            foreach (var (attacker, attacked) in expected)
            {
                var hit = words.Contains("planeswalker", StringComparison.Ordinal)
                    ? eventHits.FirstOrDefault(record => (object?)record.TargetPlayer == attacked || (object?)record.TargetCard == attacked)
                    : eventHits.FirstOrDefault(record => record.TargetCard == attacker);
                Assert.NotNull(hit);
                Assert.Equal(amount, hit.Amount);
                eventHits.Remove(hit);
            }
            Assert.Empty(eventHits);
        }
        else if (words == DoubleCounters)
        {
            foreach (var (subject, count) in counters)
            {
                var multiplier = expected.Any(pair => pair.Attacker == subject) ? doubled && subject.Controller == you ? 3 : 2 : 1;
                Assert.Equal(count * multiplier, subject.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (words.Contains(" counter ", StringComparison.Ordinal))
        {
            var toSource = !words.EndsWith(" on it.", StringComparison.Ordinal)
                && !words.EndsWith(" on that creature.", StringComparison.Ordinal);
            foreach (var (subject, count) in counters)
            {
                var triggers = toSource ? subject == source && !sourceLeaves ? expected.Count : 0
                    : expected.Count(pair => pair.Attacker == subject);
                Assert.Equal(count + triggers * (doubled && subject.Controller == you ? 2 : 1), subject.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (LifeWord().IsMatch(words))
        {
            var gain = LifeGain().Match(words) is { Success: true } life
                ? int.Parse(life.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var defend = words.StartsWith("defending player", StringComparison.Ordinal);
            var controller = words.Contains("controller loses ", StringComparison.Ordinal);
            var thatPlayer = words.StartsWith("that player loses ", StringComparison.Ordinal);
            var opponents = words.StartsWith("each opponent loses ", StringComparison.Ordinal);
            var youLose = words.Contains("you lose ", StringComparison.Ordinal);
            foreach (var seat in game.Players)
            {
                var losses = expected.Count(pair => (defend || thatPlayer) && seat == CreatureAttacksEvent.DefendingPlayerOf(pair.Defender)
                    || controller && seat == actor || opponents && seat != you || youLose && seat == you);
                var gains = words.StartsWith("its controller gains ", StringComparison.Ordinal)
                    ? (seat == actor ? expected.Count : 0) : seat == you ? expected.Count : 0;
                Assert.Equal(before[seat].LifeTotal - losses * amount + gain * gains, seat.LifeTotal);
            }
            if (words.StartsWith("you draw a card ", StringComparison.Ordinal))
                Assert.Equal(hand + expected.Count, you.Zones.Hand.CardsView.Count);
        }
        else if (lost is not null)
        {
            foreach (var pair in declarations)
                Assert.Equal(hadKeyword.Contains(pair) && !expected.Contains(pair), pair.Attacker.HasEffectiveKeyword(lost));
        }
        else if (ChangesAttacker(words))
        {
            foreach (var (subject, check) in changes) check(expected.Count(pair => pair.Attacker == subject));
        }
        else if (ChangesGroup(words))
        {
            foreach (var (controller, check) in groupChanges)
                check(words.StartsWith("creatures you control", StringComparison.Ordinal) ? controller == you ? expected.Count : 0
                    : expected.Count(pair => CreatureAttacksEvent.DefendingPlayerOf(pair.Defender) == controller));
        }
        else if (words is "you may draw a card." or "draw a card." or "you draw a card.")
            Assert.Equal(hand + expected.Count, you.Zones.Hand.CardsView.Count);
        else if (words == GainEnergy)
            Assert.Equal(energy + expected.Count, you.EnergyCounters);
        else if (words == "it connives.")
        {
            Assert.Equal(before[you].Count - expected.Count, you.Zones.Library.Count);
            Assert.Equal(hand, you.Zones.Hand.CardsView.Count);
            Assert.All(discards, card => Assert.Equal(Majik.Core.Zones.ZoneType.Graveyard, card.Zone));
            foreach (var (subject, count) in counters)
            {
                var gain = expected.Any(pair => pair.Attacker == subject) ? doubled ? 2 : 1 : 0;
                Assert.Equal(count + gain, subject.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (createdCreatures is { } token)
            token.Compare(you, you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.IsToken && !otherTokens.Contains(card)), expected.Count * token.Count * (doubled ? 2 : 1));
        else if (words == "investigate.")
            Assert.Equal(clues + expected.Count * (doubled ? 2 : 1), Tokens(CardSubtype.Clue));
        else if (words is "create a tapped Treasure token." or "create a Treasure token.")
        {
            var created = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => IsTreasure(card) && !treasures.Contains(card)).ToArray();
            Assert.Equal(expected.Count * (doubled ? 2 : 1), created.Length);
            Assert.All(created, card => Assert.Equal(words == "create a tapped Treasure token.", card.IsTapped));
        }
        else if (words == "create a Junk token.")
            Assert.Equal(junk + expected.Count * (doubled ? 2 : 1), Tokens(CardSubtype.Junk));
        else if (words == TapAndHold)
            for (var index = 0; index < held.Length; index++)
            {
                Assert.Equal(index < expected.Count, held[index].IsTapped);
                Assert.Equal(index < expected.Count, UntapStepRestrictions.ShouldSkipUntap(held[index], held[index].Controller!));
            }
        else if (tapTargets is not null)
            foreach (var (seat, target) in tapTargets)
                Assert.Equal(expected.Any(pair => CreatureAttacksEvent.DefendingPlayerOf(pair.Defender) == seat), target.IsTapped);
        else if (words.StartsWith("sacrifice ~", StringComparison.Ordinal))
            Assert.Equal(sourceLeaves || expected.Count != 0, !source.IsPresentOnBattlefield);
        else
        {
            Assert.NotNull(mill);
            foreach (var seat in game.Players)
            {
                var times = mill.Subject == "defending player"
                    ? expected.Count(pair => CreatureAttacksEvent.DefendingPlayerOf(pair.Defender) == seat)
                    : mill.Names(seat, you, millTarget) ? expected.Count : 0;
                Assert.Equal(Math.Max(0, before[seat].Count - mill.Count * times), seat.Zones.Library.Count);
            }
        }
    }
}
