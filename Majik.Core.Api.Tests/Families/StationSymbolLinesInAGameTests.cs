using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The lines under the station symbols (CR 722.2) of every station card that has a definition, each played at two and
/// four seats. With one charge counter fewer than the number the permanent has none of what the symbol gives it; with the
/// number it has each ability the line prints, and at the creature symbol it is a creature of the printed size (CR
/// 722.2b). A triggered or activated child also plays its printed event or cost and its effect.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("station-symbol")]
public sealed class StationSymbolLinesInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame((card, _) => Play(card, 2));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The cards played are those a definition builds: a card with a line no family reads has none.</summary>
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    private static readonly StationSymbolFamily Family = new();

    public static TheoryData<string, int> EveryCardAtTwoAndFourSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in FamilyRegistry.LineFamily("station-symbol").PlayedCards().Order(StringComparer.Ordinal))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task TheLinesUnderEachSymbolComeWithItsNumber(string name, int seats) => await Play(name, seats);

    // A family game of an ordinary card cannot prove a reading that exists only under a station symbol.
    [Fact]
    public void AnInnerReadingWithNoOrdinaryGameHasANamedGameOfTheStationCard()
    {
        var lines = CardRecords.All.Values.Where(record => record.Lines.All(line => line.IsProved))
            .SelectMany(record => record.Lines.Select(line => (record.Card, Line: line))).ToList();
        const string prefix = "family:station-symbol(";
        var ordinary = lines.SelectMany(pair => pair.Line.ProvedBy)
            .Where(proof => proof.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)
                && !proof.StartsWith(prefix, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var (card, line) in lines)
        foreach (var station in line.ProvedBy.Where(proof => proof.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var inner = station[prefix.Length..^1].Split('|', 4)[^1];
            if (!ordinary.Contains(inner) && !line.ProvedBy.Any(proof =>
                !proof.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal) && FamilyRegistry.IsRealGame(proof).Real))
                missing.Add($"{card} line {line.Line}: {inner}");
        }
        missing.Should().BeEmpty("a reading played nowhere else needs a named game that plays this printed line");
    }

    private static async Task Play(string name, int seats)
    {
        var symbols = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Abilities.OfType<StationSymbolDef>()
            .OrderBy(symbol => symbol.Counters).ToList();
        symbols.Should().NotBeEmpty(name);
        // Each line of the card read as under its symbol is one of the definition's (CR 722.2a).
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(card).Select(line => Family.Read(card, line)).OfType<LineReading>()
            .SelectMany(reading => Family.DefineOn(card, reading)!.Value.OfType<StationSymbolDef>()).ToList();
        printed.GroupBy(line => line.Counters).OrderBy(group => group.Key)
            .Select(group => (group.Key, Lines: string.Join(",", group.SelectMany(line => line.Abilities))))
            .Should().Equal(symbols.Select(symbol => (symbol.Counters, Lines: string.Join(",", symbol.Abilities))), name);

        using var game = Table.New(atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var atRest = source.Abilities.Count;
        var given = 0;
        foreach (var symbol in symbols)
        {
            source.Counters.Add(CounterType.Charge, symbol.Counters - 1 - source.Counters.Count(CounterType.Charge));
            source.Abilities.Count.Should().Be(atRest + given, $"{name}: {symbol.Counters - 1} counters");
            source.IsEffectivelyCreature().Should().Be(symbols.Any(s => s.Creature is not null && s.Counters < symbol.Counters), name);

            source.Counters.Add(CounterType.Charge, 1);
            given += symbol.Abilities.Count;
            source.Abilities.Count.Should().Be(atRest + given, $"{name}: {symbol.Counters} counters");
            foreach (var keyword in symbol.Abilities.OfType<Layers.AbilityDef.Keyword>())
                source.HasEffectiveKeyword(keyword.Name).Should().BeTrue($"{name}: {keyword.Name}");
            if (symbol.Creature is { } box)
            {
                source.IsEffectivelyCreature().Should().BeTrue(name);
                // A card whose own group bonus reaches itself is bigger; its own game checks by how much.
                if (!symbols.SelectMany(s => s.Abilities).OfType<Layers.AbilityDef.Static>().Any())
                    (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((box.Power, box.Toughness), name);
            }
        }
        if (symbols.SelectMany(symbol => symbol.Abilities).Any(ability => ability is TriggeredAbilityDef))
            await StationTriggerCardsInAGameTests.PlayPrintedTrigger(name, seats);
        if (symbols.SelectMany(symbol => symbol.Abilities).Any(ability => ability is ActivatedAbilityDef))
            await StationActivationCardsInAGameTests.PlayPrintedActivation(name, seats);
    }
}
