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
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the printed watcher with a player, their planeswalker and a different seat as defenders.</summary>
internal static partial class WatchedAttackPrintedGame
{
    private const string TapAndHold = "tap target nonland permanent an opponent controls. That permanent doesn't untap during its controller's next untap step.";
    private const string DoubleCounters = "double the number of +1/+1 counters on it.";
    private const string AttackerController = "that creature's controller";
    private const string GainEnergy = "you get {E} .";

    // A printed quantity stays the expected result even when the installed line is mutated.
    [GeneratedRegex(@"\b(\d+) (?:damage|life)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Points();

    [GeneratedRegex(@"with power (\d+) or (less|greater)", RegexOptions.CultureInvariant)]
    private static partial Regex PowerBound();

    [GeneratedRegex(@"(?:a|an|another) ([A-Z][a-z]+) ", RegexOptions.CultureInvariant)]
    private static partial Regex CreatureKind();

    [GeneratedRegex(@"gain (\d+) life", RegexOptions.CultureInvariant)]
    private static partial Regex LifeGain();

    internal static bool Knows(string line)
    {
        var comma = AfterAttack(line);
        if (comma < 0) return false;
        var words = line[(comma + 2)..];
        return words.Contains(" damage ", StringComparison.Ordinal)
            || words.Contains(" counter ", StringComparison.Ordinal)
            || words.Contains(" life", StringComparison.Ordinal)
            || MillOf(words) is not null
            || ChangesAttacker(words) || ChangesGroup(words)
            || words is "you may draw a card." or "draw a card." or "you draw a card." or "investigate."
                or "create a tapped Treasure token." or "create a Treasure token." or "create a Junk token."
                or TapAndHold or DoubleCounters or GainEnergy or "it connives."
            || words.StartsWith("sacrifice ~", StringComparison.Ordinal);
    }

    private static int AfterAttack(string line)
    {
        var attack = line.IndexOf(" attacks", StringComparison.Ordinal);
        return attack < 0 ? -1 : line.IndexOf(", ", attack, StringComparison.Ordinal);
    }

    private static bool ChangesAttacker(string words) =>
        words.EndsWith(" until end of turn.", StringComparison.Ordinal)
        && (words.StartsWith("it gets ", StringComparison.Ordinal) || words.StartsWith("it gains ", StringComparison.Ordinal)
            || words.StartsWith("that creature gets ", StringComparison.Ordinal)
            || words.StartsWith("that creature gains ", StringComparison.Ordinal));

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
        var actor = owns || atOpponent ? you : foe;
        var defender = actor == you ? foe : you;
        if (atEnchanted) source.AttachAura(defender);
        var watcher = game.Place(defender, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), defender));
        game.SetTurn(actor, StepStateType.DeclareAttackers);

        var ground = (Permanent)game.Place(actor, "Grizzly Bears");
        var flying = (Permanent)game.Place(actor, "Storm Crow");
        var walkerAttacker = (Permanent)game.Place(actor, "Grizzly Bears");
        var declarations = new List<(Permanent Attacker, object Defender)>
        {
            (ground, defender), (flying, defender), (walkerAttacker, watcher),
        };
        if (game.Players.FirstOrDefault(seat => seat != you && seat != foe) is { } another)
            declarations.Add(((Permanent)game.Place(actor, "Storm Crow"), another));
        var othersOnly = head.Contains("another creature", StringComparison.Ordinal);
        if (othersOnly && source.Controller == actor && CurrentCharacteristics.IsCreatureOnBattlefield(source))
        {
            source.ClearSummoningSickness();
            declarations.Add((source, defender));
        }
        var bound = PowerBound().Match(head);
        if (bound.Success) declarations.Add((Make("Fixture Strong Attacker", 5), defender));
        var kind = CreatureKind().Match(head);
        var qualified = new HashSet<Permanent>();
        if (kind.Success && Enum.TryParse<CardSubtype>(kind.Groups[1].Value, out var subtype))
        {
            var matching = Make("Fixture Matching Attacker", 2, subtype: subtype);
            qualified.Add(matching);
            declarations.Add((matching, defender));
        }
        if (head.Contains("a Mount or Vehicle", StringComparison.Ordinal))
        {
            var vehicle = Make("Fixture Vehicle Attacker", 2, subtype: CardSubtype.Vehicle);
            qualified.Add(vehicle);
            declarations.Add((vehicle, defender));
        }
        if (head.Contains("Insect, Leech, Slug, or Worm", StringComparison.Ordinal))
        {
            foreach (var type in new[] { CardSubtype.Insect, CardSubtype.Leech, CardSubtype.Slug, CardSubtype.Worm })
            {
                var matching = Make("Fixture Matching Attacker", 2, subtype: type);
                qualified.Add(matching);
                declarations.Add((matching, defender));
            }
        }
        if (head.Contains("equipped creature", StringComparison.Ordinal) || head.Contains("enchanted or equipped", StringComparison.Ordinal))
        {
            var matching = Make("Fixture Equipped Attacker", 2);
            var equipment = CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment);
            var bearer = (Permanent)game.Place(actor, DefinitionBuild.Build(equipment.Build(), actor));
            bearer.AttachTo(matching);
            qualified.Add(matching);
            declarations.Add((matching, defender));
        }
        if (head.Contains("an enchanted creature", StringComparison.Ordinal) || head.Contains("enchanted or equipped", StringComparison.Ordinal))
        {
            var matching = Make("Fixture Enchanted Attacker", 2);
            var aura = CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
            var enchantment = (Permanent)game.Place(actor, DefinitionBuild.Build(aura.Build(), actor));
            enchantment.AttachAura(matching);
            qualified.Add(matching);
            declarations.Add((matching, defender));
        }
        if (head.Contains("a white creature", StringComparison.Ordinal))
        {
            var white = Make("Fixture White Attacker", 2, mana: "{W}");
            qualified.Add(white);
            declarations.Add((white, defender));
        }
        if (head.Contains("a commander", StringComparison.Ordinal))
        {
            var commander = Make("Fixture Commander", 2);
            game.Game.Commanders.Designate(commander, actor, null);
            qualified.Add(commander);
            declarations.Add((commander, defender));
        }
        if (head.Contains("+1/+1 counter on it attacks", StringComparison.Ordinal)
            || head.Contains("with a counter on it attacks", StringComparison.Ordinal))
        {
            var bearing = Make("Fixture Bearer", 2);
            bearing.Counters.Add(CounterType.PlusOnePlusOne, 2);
            qualified.Add(bearing);
            declarations.Add((bearing, defender));
        }
        foreach (var keyword in new[] { "deathtouch", "haste", "menace", "trample" })
        {
            if (!head.Contains("with " + keyword, StringComparison.Ordinal)) continue;
            var matching = Make("Fixture Keyword Attacker", 2, keyword: keyword);
            qualified.Add(matching);
            declarations.Add((matching, defender));
        }
        var power = bound.Success ? int.Parse(bound.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var expected = declarations.Where(pair =>
            (!othersOnly || pair.Attacker != source)
            && (!atYou || pair.Defender == defender || atWalker && pair.Defender == watcher)
            && (!atEnchanted || pair.Defender == defender)
            && (!atOpponent || pair.Defender is Majik.Core.Players.Player || head.Contains("an opponent controls", StringComparison.Ordinal))
            && (qualified.Count == 0 || qualified.Contains(pair.Attacker))
            && (!head.Contains("without flying", StringComparison.Ordinal) || pair.Attacker.Name != "Storm Crow")
            && (!head.Contains("with flying", StringComparison.Ordinal) || pair.Attacker.Name == "Storm Crow")
            && (!bound.Success || (bound.Groups[2].Value == "less"
                ? pair.Attacker.GetEffectivePower() <= power : pair.Attacker.GetEffectivePower() >= power))).ToArray();

        Permanent Make(string name, int strength, CardSubtype? subtype = null, string mana = "", string? keyword = null)
        {
            var builder = CardDefinition.Creature(name, mana, strength, 4);
            if (subtype is { } type) builder.WithSubtype(type);
            if (keyword is not null) builder.WithKeyword(keyword);
            return (Permanent)game.Place(actor, DefinitionBuild.Build(builder.Build(), actor));
        }
        var discards = words == "it connives." ? expected.Select(_ => game.Place(you, "Grizzly Bears", Majik.Core.Zones.ZoneType.Hand)).ToArray() : [];
        foreach (var card in discards) game.Script(you).QueueFromHand(card);
        var before = game.Players.ToDictionary(seat => seat, seat => (seat.LifeTotal, seat.Zones.Library.Count));
        var hand = you.Zones.Hand.CardsView.Count;
        var energy = you.EnergyCounters;
        int Tokens(CardSubtype type) => you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card =>
            card.IsToken && card.HasSubtype(type));
        var clues = Tokens(CardSubtype.Clue);
        var treasures = Tokens(CardSubtype.Treasure);
        var junk = Tokens(CardSubtype.Junk);
        var hits = game.Record<DamageDealtEvent>();
        var changes = ChangesAttacker(words) ? declarations.Where(pair => !sourceLeaves || pair.Attacker != source)
            .Select(pair => (pair.Attacker, Check: TurnChangeWords.Of(words).Watch(pair.Attacker))).ToArray() : [];
        var groupChanges = ChangesGroup(words) ? game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(subject => (!sourceLeaves || subject != source) && CurrentCharacteristics.IsCreatureOnBattlefield(subject))
            .Select(subject => (subject.Controller, Check: TurnChangeWords.Of(words).Watch(subject))).ToArray() : [];
        var counters = declarations.Select(pair => pair.Attacker).Append(source).Distinct()
            .ToDictionary(subject => subject, subject => subject.Counters.Count(CounterType.PlusOnePlusOne));
        var held = words == TapAndHold ? TapVictims.Arrange(game, you, head, words[..words.IndexOf('.')], expected.Length + 1,
            chooseFromLegalTargets: true) : [];
        var mill = MillOf(words);
        var millTarget = mill?.Subject == AttackerController ? actor : foe;
        if (mill?.Targets == true) MillInstructionGame.Aim(game, you);
        if (words.StartsWith("you may ", StringComparison.Ordinal))
            foreach (var _ in expected) game.Script(you).QueueYesNo(true);
        await DefendingPlayerDamageInAGameTests.Declare(game, actor, [.. declarations]);
        await DefendingPlayerDamageInAGameTests.Announce(game, actor);
        Assert.Equal(expected.Length, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == source));
        if (sourceLeaves) game.Leave(source, Majik.Core.Zones.ZoneType.Exile);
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
                var triggers = toSource ? subject == source && !sourceLeaves ? expected.Length : 0
                    : expected.Count(pair => pair.Attacker == subject);
                Assert.Equal(count + triggers * (doubled && subject.Controller == you ? 2 : 1), subject.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (words.Contains(" life", StringComparison.Ordinal))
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
                Assert.Equal(before[seat].LifeTotal - losses * amount + (seat == you ? gain * expected.Length : 0), seat.LifeTotal);
            }
            if (words.StartsWith("you draw a card ", StringComparison.Ordinal))
                Assert.Equal(hand + expected.Length, you.Zones.Hand.CardsView.Count);
        }
        else if (ChangesAttacker(words))
        {
            foreach (var (subject, check) in changes) check(expected.Count(pair => pair.Attacker == subject));
        }
        else if (ChangesGroup(words))
        {
            foreach (var (controller, check) in groupChanges)
                check(words.StartsWith("creatures you control", StringComparison.Ordinal) ? controller == you ? expected.Length : 0
                    : expected.Count(pair => CreatureAttacksEvent.DefendingPlayerOf(pair.Defender) == controller));
        }
        else if (words is "you may draw a card." or "draw a card." or "you draw a card.")
            Assert.Equal(hand + expected.Length, you.Zones.Hand.CardsView.Count);
        else if (words == GainEnergy)
            Assert.Equal(energy + expected.Length, you.EnergyCounters);
        else if (words == "it connives.")
        {
            Assert.Equal(before[you].Count - expected.Length, you.Zones.Library.Count);
            Assert.Equal(hand, you.Zones.Hand.CardsView.Count);
            Assert.All(discards, card => Assert.Equal(Majik.Core.Zones.ZoneType.Graveyard, card.Zone));
            foreach (var (subject, count) in counters)
            {
                var gain = expected.Any(pair => pair.Attacker == subject) ? doubled ? 2 : 1 : 0;
                Assert.Equal(count + gain, subject.Counters.Count(CounterType.PlusOnePlusOne));
            }
        }
        else if (words == "investigate.")
            Assert.Equal(clues + expected.Length * (doubled ? 2 : 1), Tokens(CardSubtype.Clue));
        else if (words is "create a tapped Treasure token." or "create a Treasure token.")
            Assert.Equal(treasures + expected.Length * (doubled ? 2 : 1), Tokens(CardSubtype.Treasure));
        else if (words == "create a Junk token.")
            Assert.Equal(junk + expected.Length * (doubled ? 2 : 1), Tokens(CardSubtype.Junk));
        else if (words == TapAndHold)
            for (var index = 0; index < held.Length; index++)
            {
                Assert.Equal(index < expected.Length, held[index].IsTapped);
                Assert.Equal(index < expected.Length, UntapStepRestrictions.ShouldSkipUntap(held[index], held[index].Controller!));
            }
        else if (words.StartsWith("sacrifice ~", StringComparison.Ordinal))
            Assert.Equal(sourceLeaves || expected.Length != 0, !source.IsPresentOnBattlefield);
        else
        {
            Assert.NotNull(mill);
            foreach (var seat in game.Players)
            {
                var times = mill.Subject == "defending player"
                    ? expected.Count(pair => CreatureAttacksEvent.DefendingPlayerOf(pair.Defender) == seat)
                    : mill.Names(seat, you, millTarget) ? expected.Length : 0;
                Assert.Equal(Math.Max(0, before[seat].Count - mill.Count * times), seat.Zones.Library.Count);
            }
        }
    }
}
