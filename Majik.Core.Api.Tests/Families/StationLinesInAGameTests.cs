using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The printed "Station" line (CR 702.184a) of every Spacecraft and Planet of the pool, each played at two and four seats.
/// A card that has a definition is played as itself. A station card with a line no family reads yet has none, so its game
/// is of a test definition with the card's name, card type and subtype and the one ability the family reads off the card.
/// In each a creature that arrived this turn is tapped, nobody else's creature is offered, and the charge counters equal
/// its power.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("station")]
public sealed class StationLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2),
        canPlay: name => NamedCardFactory.DeclaredDefinitionOf(name) is not null);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly StationFamily Family = new();

    // Every pool card with a printed line the family reads, with its reading.
    private static readonly Lazy<IReadOnlyDictionary<string, (CardEntity Card, LineReading Reading)>> Cards = new(() =>
        FamilyCards.PoolLines()
            .Select(pool => (pool.Card, Reading: pool.Lines.Select(line => Family.Read(pool.Card, line)).SingleOrDefault(r => r is not null)))
            .Where(found => found.Reading is not null)
            .ToDictionary(found => found.Card.Name, found => (found.Card, found.Reading!), StringComparer.Ordinal));

    public static TheoryData<string, int> EveryStationCardAtTwoAndFourSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Cards.Value.Keys.Order(StringComparer.Ordinal))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    [Fact]
    public void EveryPrintedStationLineOfThePoolIsRead()
    {
        var printed = FamilyCards.PoolLines()
            .Where(pool => pool.Lines.Any(line => line.RecordText == "Station" || line.RecordText.StartsWith("Station (", StringComparison.Ordinal)))
            .Select(pool => pool.Card.Name).ToList();

        printed.Should().HaveCountGreaterThanOrEqualTo(66);
        Cards.Value.Keys.Should().BeEquivalentTo(printed);
        Cards.Value.Values.Count(c => c.Card.TypeLine.Contains("Planet", StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(5);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(EveryStationCardAtTwoAndFourSeats))]
    public async Task TheStationLineTapsAnotherCreatureForItsPower(string name, int seats) => await Play(name, seats);

    private static async Task Play(string name, int seats)
    {
        var (card, reading) = Cards.Value[name];
        var ability = Family.Define(reading)!.Value.Single();
        var planet = card.TypeLine.Contains("Planet", StringComparison.Ordinal);
        var definition = planet
            ? CardDefinition.Land(name).WithSubtypes(CardSubtype.Planet).WithAbility(ability).Build()
            : CardDefinition.Artifact(name, card.ManaCost ?? "").WithSubtypes(CardSubtype.Spacecraft).WithAbility(ability).Build();
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var real = NamedCardFactory.DeclaredDefinitionOf(name);
        var source = (Permanent)(real is null
            ? game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice))
            : game.Place(game.Alice, name));
        var activated = source.Abilities.OfType<ActivatedAbility>().Single(a => a.Definition == ability);
        var theirs = game.Players.Skip(1).Select(p => (Permanent)game.Place(p, "Grizzly Bears")).ToList();

        (await game.ActivateAsync(game.Alice, activated)).Should().BeFalse($"{name}: there is no creature of yours to tap");
        var giant = (Permanent)game.Enter(game.Alice, "Hill Giant");
        (await game.ActivateAsync(game.Alice, activated)).Should().BeTrue($"{name}: a creature that just arrived can pay");
        giant.IsTapped.Should().BeTrue();
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Charge).Should().Be(3, name);
        var turns = real?.Faces[0].Abilities.OfType<StationSymbolDef>().SingleOrDefault(s => s.Creature is not null)?.Counters;
        source.IsEffectivelyCreature().Should().Be(turns <= 3, $"{name}: three counters");
        theirs.Should().OnlyContain(creature => !creature.IsTapped);
    }
}
