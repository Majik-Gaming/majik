using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "[Kind] spells [you control] can't be countered." (CR 101.2, 604.1, 611.3a): with the permanent in play, you and the
/// other seat each cast sample spells of several kinds, and every one is countered every way; the ones of the kind resolve,
/// the near misses do not. With "you control" only yours do (CR 109.5). Once the source has left, none does.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(SpellsCannotBeCounteredFamily.FamilyName)]
public sealed class KindSpellsCannotBeCounteredInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + SpellsCannotBeCounteredFamily.FamilyName;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static SpellsCannotBeCounteredFamily Family => FamilyRegistry.Reader<SpellsCannotBeCounteredFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimProtectsItsKind(string name) => PlayCard(name, Variant.Plain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimProtectsItsKindAtFourSeats(string name)
    {
        using var floor = Table.SeatAtLeast(4);
        await PlayCard(name, Variant.Plain);
    }

    // The source on the battlefield with its printed lines, the samples cast and countered every way.
    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var line = Family.LinesOf(name).Single();
        var kind = SampleSpells.Kind.Of(line.Parameters);
        var source = table.Put(name);

        await SampleSpells.PlayAll(game, table.You, table.Foe, kind, $"{name} ({variant})");

        ScenarioKit.Leave(game, source);
        await SampleSpells.PlayAll(game, table.You, table.Foe, kind.Nothing, $"{name} gone (CR 611.3a)");
    }

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new SpellsCannotBeCounteredProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EachKind(LineReading reading) => ProofRunner.For(new SpellsCannotBeCounteredProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryCard_ForAPlayerWhoDoesNotOwnIt() =>
        new SpellsCannotBeCounteredProof().Sweep("", Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryCard_ForTheThirdSeat() =>
        new SpellsCannotBeCounteredProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryCard_AsACopy() =>
        new SpellsCannotBeCounteredProof().Sweep("", Variant.Copy, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    // PlayCard takes the source away between two rounds, so the last known information is every card's.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public Task LastKnownInformation_TheSourceLeft() =>
        new SpellsCannotBeCounteredProof().Sweep("", Variant.Plain, PlayCard, output);
}
