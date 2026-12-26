using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="TargetedRemovalSpellFamily"/>, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetedRemovalSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + TargetedRemovalSpellFamily.FamilyName;
    private const string Destroys = TargetedRemovalSpellFamily.Destroys;
    private const string Exiles = TargetedRemovalSpellFamily.Exiles;

    private static TargetedRemovalSpellProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Exiles)]
    public Task Baseline_EveryReadingRemovesWhatItsWordsName(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetedRemovalSpellFamily.FamilyName, parameters));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Destroys)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Exiles)]
    public Task ControlChange_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, TargetedRemovalSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Destroys)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Exiles)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, TargetedRemovalSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.Copy, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Copy, Partition = Exiles)]
    public Task Copy_EveryCard_TheCopyTakesItsOwnTarget(string partition) =>
        Proof().Sweep(partition, Variant.Copy, TargetedRemovalSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Destroys)]
    [InlineData(Exiles)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Destroys)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Exiles)]
    public Task LastKnownInformation_EveryCard_CounteredAndBlinked(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetedRemovalSpellGame.CounteredAndBlinked, output);

    // CR 614.6: Rest in Peace exiles the destroyed permanent instead, and the resolved spell.
    [Theory]
    [InlineData("Doom Blade", "1B", Destroys)]
    [InlineData("Utter End", "2WB", Exiles)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Destroys)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Exiles)]
    public async Task Replacement_RestInPeaceExilesTheRemovedPermanent(string name, string mana, string partition)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, TargetedRemovalSpellGame.Deck);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.SetTurn(game.Alice);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Exile);
        spell.Zone.Should().Be(ZoneType.Exile);
    }
}
