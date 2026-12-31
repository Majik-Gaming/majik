using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards this family claims enter with their printed number, including after cast and turn conditions
/// (CR 107.3m, 122.6, 614.12). A move observer sees the counters and a counter observer sees a single placement.</summary>
[PlaysFamily(OwnEntryCountersFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class OwnEntryCountersLineGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly OwnEntryCountersFamily Reader = new();

    public static IPlaysLine LineGame { get; } = new CardLineGame(async (name, lines) =>
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var line in lines)
        {
            var frame = Frame(row, line.Reading);
            await CheckEntry(row, frame, enabled: true);
            if (frame.Condition is not null || frame.Amount is not QuantityDef.Fixed)
                await CheckEntry(row, frame, enabled: false);
        }
    });

    public static bool Selects(CardEntity row) =>
        NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces.SelectMany(face => face.Abilities)
            .OfType<OwnEntryCountersDef>().Any(Supported) == true;

    public static bool Plays(CardEntity row, PrintedLine line) =>
        Reader.Read(row, line) is { } reading && Supported(Frame(row, reading));

    public static TheoryData<string, int> Cards()
    {
        var result = new TheoryData<string, int>();
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue).Where(Selects))
        {
            result.Add(card.Name, 2);
            result.Add(card.Name, 4);
        }
        return result;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryReadEntryActsBeforePriority(string name, int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lines = PrintedLines.Of(row).Select(line => (line, reading: Reader.Read(row, line)))
            .Where(item => item.reading is { } reading && Supported(Frame(row, reading)))
            .Select(item => new FoundLine(name, item.line.Number, item.line.RecordText, item.reading!)).ToArray();
        Assert.NotEmpty(lines);
        await LineGame.Play(name, lines);
    }

    private static bool Supported(OwnEntryCountersDef frame) =>
        (frame.Amount is QuantityDef.Fixed { Value: > 0 } or QuantityDef.X or QuantityDef.TurnCount or QuantityDef.LifeGainedThisTurn or QuantityDef.CastManaSpent.Total
            || frame.Amount.AsCounted is { Expression: Quantity.CountOf { Selector: ZoneSelector } }
            || frame.Amount is QuantityDef.Scaled
                { Inner: QuantityDef.TurnCount or QuantityDef.CastManaSpent.Colors
                    or QuantityDef.CastCount { Fact: QuantityDef.CastFact.Kicks } })
        && (frame.Condition is null or ConditionDef.CountAtLeast
            { Count: QuantityDef.TurnCount or QuantityDef.CastCount or QuantityDef.CastManaSpent or QuantityDef.ModifiedCreatures }
            || frame.Condition is ConditionDef.YouControl or ConditionDef.YouAttackedWithAtLeast);

    private static OwnEntryCountersDef Frame(CardEntity row, LineReading line) =>
        Assert.Single(Reader.DefineOn(row, line)!.Value.OfType<OwnEntryCountersDef>());

    private static async Task CheckEntry(CardEntity row, OwnEntryCountersDef frame, bool enabled)
    {
        using var game = Table.New(deck: ["Forest"]);
        var card = game.Place(game.Alice, row.Name, ZoneType.Hand);
        // A separate entry trigger may target a creature after the observed arrival.
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        var scales = frame.Kind == CounterType.PlusOnePlusOne && card.HasType(CardType.Creature);
        if (scales) game.Place(game.Alice, "Hardened Scales");
        var placements = new List<int>();
        int? onArrival = null;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(e =>
        {
            if (ReferenceEquals(e.Target, card) && e.CounterType == frame.Kind) placements.Add(e.Amount);
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && ReferenceEquals(e.ArrivedCard, card))
                onArrival = Assert.IsAssignableFrom<Permanent>(card).Counters.Count(frame.Kind);
        });

        var cast = true;
        var mana = Regex.Replace(row.ManaCost ?? "", @"\{([WUBRG])/[WUBRG]\}", "{$1}");
        var x = 0;
        var attack = false;
        var condition = await ArrangeCondition();
        if (enabled && frame.Amount is QuantityDef.Scaled
            { Inner: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.OtherSpellsCast } }) await CastOtherSpell();
        var amount = ArrangeAmount();
        if (cast && card.ManaCostValue.HasX)
        {
            game.Script(game.Alice).QueueX(x);
            mana = mana.Replace("{X}", x == 0 ? "" : "{2}", StringComparison.Ordinal);
        }
        if (card.HasType(CardType.Land))
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card)));
        else if (!cast)
            game.MoveOntoBattlefield(game.Alice, card);
        else if (attack)
        {
            var attacker = (Creature)game.Place(game.Alice, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
            {
                game.AddMana(game.Alice, mana);
                return new PriorityAction.CastSpell(card, []);
            });
            await game.RunTurnAsync(game.Alice);
        }
        else if (frame.Amount is QuantityDef.Scaled { Inner: QuantityDef.CastCount { Fact: QuantityDef.CastFact.Kicks } })
        {
            var source = Assert.IsAssignableFrom<Card>(card);
            var paid = !enabled ? default : source.PrintedKickers.Length == 2 ? new KickerChoices(1, 1) : new(2);
            await LinkedKickerInAGameTests.PayPrintedKickers(game, source, paid);
        }
        else
        {
            game.AddMana(game.Alice, mana);
            Assert.True(await game.CastAsync(game.Alice, card));
        }
        await game.ResolveAsync();

        var expected = condition == frame.Unless ? 0 : amount;
        if (expected > 0 && scales) expected++;
        Assert.Equal(expected, onArrival);
        Assert.Equal(expected > 0 ? [expected] : Array.Empty<int>(), placements);

        int ArrangeAmount()
        {
            if (frame.Amount is QuantityDef.Fixed number) return number.Value;
            if (frame.Amount is QuantityDef.X)
            {
                if (!enabled)
                {
                    cast = false;
                    return 0;
                }
                x = 2;
                return x;
            }
            if (!enabled)
            {
                if (frame.Amount is QuantityDef.CastManaSpent or QuantityDef.Scaled { Inner: QuantityDef.CastManaSpent }) cast = false;
                return 0;
            }
            if (frame.Amount is QuantityDef.Scaled { Inner: QuantityDef.CastCount { Fact: QuantityDef.CastFact.Kicks }, Multiplier: var kicks })
                return 2 * kicks;
            if (frame.Amount is QuantityDef.CastManaSpent.Total)
            {
                x = 2;
                return ManaCost.Parse(mana.Replace("{X}", "{2}", StringComparison.Ordinal)).TotalValue;
            }
            if (frame.Amount is QuantityDef.Scaled { Inner: QuantityDef.CastManaSpent.Colors, Multiplier: var multiplier })
                return multiplier * mana.Distinct().Count(c => c is 'W' or 'U' or 'B' or 'R' or 'G');
            if (frame.Amount.AsCounted is { Expression: Quantity.CountOf { Selector: ZoneSelector selection }, Each: var each })
            {
                if (selection.Filter is ObjectFilter.And
                    { A: ObjectFilter.HasCardType { Type: CardType.Land }, B: ObjectFilter.IsTappedNow })
                {
                    game.Place(game.Alice, "Forest");
                    foreach (var player in game.Players)
                        Assert.IsAssignableFrom<Permanent>(game.Place(player, "Forest")).Tap();
                    return game.Players.Count * (each ?? 1);
                }
                PutCountedObject(selection);
                return each ?? 1;
            }
            if (frame.Amount is QuantityDef.Scaled { Inner: QuantityDef.TurnCount inner, Multiplier: var times })
                return times * TurnCount(inner.Fact);
            if (frame.Amount is QuantityDef.LifeGainedThisTurn)
            {
                game.Alice.GainLife(2);
                return 2;
            }
            return TurnCount(Assert.IsType<QuantityDef.TurnCount>(frame.Amount).Fact);
        }

        void PutCountedObject(ZoneSelector selection)
        {
            var noun = frame.Amount.CountedNoun(plural: frame.Amount is not QuantityDef.Scaled)
                ?? (frame.Amount as QuantityDef.Scaled)?.Inner.CountedNoun(plural: false)
                ?? AffectedGroupFamily.PrintSweepGroup(new Affected.Each(selection, distributive: true))
                ?? throw new InvalidOperationException("The selector has no counted noun.");
            var sample = noun switch
            {
                var text when text.Contains("instant and sorcery", StringComparison.Ordinal) => "Lightning Bolt",
                var text when text.Contains("Gate", StringComparison.Ordinal) => "Azorius Guildgate",
                var text when text.Contains("Human", StringComparison.Ordinal) => "Elite Vanguard",
                var text when text.Contains("Ooze", StringComparison.Ordinal) => "Scavenging Ooze",
                var text when text.Contains("Zombie", StringComparison.Ordinal) => "Diregraf Ghoul",
                var text when text.StartsWith("land", StringComparison.Ordinal) => "Forest",
                var text when text.StartsWith("artifact", StringComparison.Ordinal) => "Ornithopter",
                _ => "Grizzly Bears",
            };
            var counted = game.Place(game.Alice, sample, selection.Zone);
            if (noun.Contains("+1/+1", StringComparison.Ordinal))
                Assert.IsAssignableFrom<Permanent>(counted).Counters.Add(CounterType.PlusOnePlusOne, 1);
        }

        int TurnCount(QuantityDef.TurnFact fact)
        {
            switch (fact)
            {
                case QuantityDef.TurnFact.CreatureDeaths:
                    game.Leave(game.Place(game.Bob, "Grizzly Bears"), ZoneType.Graveyard);
                    return 1;
                case QuantityDef.TurnFact.Departures:
                    game.Leave(game.Place(game.Alice, "Forest"), ZoneType.Hand);
                    return 1;
                case QuantityDef.TurnFact.OpponentLifeLost:
                    game.Bob!.LoseLife(2);
                    return 2;
                case QuantityDef.TurnFact.OtherSpellsCast:
                    return 1;
                default:
                    throw new InvalidOperationException($"No game for {fact}.");
            }
        }

        async Task<bool> ArrangeCondition()
        {
            switch (frame.Condition)
            {
                case null:
                    return true;
                case ConditionDef.YouControl:
                    if (enabled) game.Place(game.Alice, "Colossal Dreadmaw");
                    return enabled;
                case ConditionDef.YouAttackedWithAtLeast { Creatures: 1 }:
                    return attack = enabled;
                case ConditionDef.CountAtLeast { Count: QuantityDef.ModifiedCreatures }:
                    if (enabled) Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"))
                        .Counters.Add(CounterType.PlusOnePlusOne, 1);
                    return enabled;
                case ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.SpellsCast } }:
                    if (!enabled) return false;
                    await CastOtherSpell();
                    return true;
                case ConditionDef.CountAtLeast { Count: QuantityDef.TurnCount turn }:
                    return enabled && TurnCount(turn.Fact) > 0;
                case ConditionDef.CountAtLeast { Count: QuantityDef.CastCount }:
                    return cast = enabled;
                case ConditionDef.CountAtLeast { Count: QuantityDef.CastManaSpent payment }:
                    if (payment is QuantityDef.CastManaSpent.Colors && enabled)
                        mana = "2WUR";
                    else if (frame.Unless) cast = enabled;
                    else if (enabled)
                    {
                        var printed = (payment as QuantityDef.CastManaSpent.OfColor)?.Color ?? ManaColor.Green;
                        var color = printed == ManaColor.Blue ? 'U' : printed.ToString()[0];
                        mana = new string(color, ManaCost.Parse(mana).TotalValue);
                    }
                    return enabled;
                default:
                    throw new InvalidOperationException("No game for this entry condition.");
            }
        }

        async Task CastOtherSpell()
        {
            var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
            game.AddMana(game.Alice, "R");
            Assert.True(await game.CastAsync(game.Alice, bolt, game.Bob));
            await game.ResolveAsync();
        }
    }
}
