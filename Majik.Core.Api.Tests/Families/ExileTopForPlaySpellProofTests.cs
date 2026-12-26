using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="ExileTopForPlaySpellFamily"/>, each a real game: the baseline plays every reading the
/// pool prints, and the other scenarios sweep the per-card game of every claimed card of each partition.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ExileTopForPlaySpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + ExileTopForPlaySpellFamily.FamilyName;
    private const string Printed = ExileTopForPlaySpellFamily.Printed;
    private const string Announced = ExileTopForPlaySpellFamily.Announced;

    private static ExileTopForPlaySpellProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Printed)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Announced)]
    public Task Baseline_EveryReadingExilesItsCardsForItsDuration(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(ExileTopForPlaySpellFamily.FamilyName, parameters));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Printed)]
    [InlineData(Announced)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Printed)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Announced)]
    public Task ControlChange_EveryCard_ItsCasterExilesFromTheirOwnLibrary(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, ExileTopForPlaySpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Printed)]
    [InlineData(Announced)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Printed)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Announced)]
    public Task ThreeSeats_EveryCard_CastByTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, ExileTopForPlaySpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Printed)]
    [InlineData(Announced)]
    [ProvesFamily(F, Scenario.Copy, Partition = Printed)]
    [ProvesFamily(F, Scenario.Copy, Partition = Announced)]
    public Task Copy_EveryCard_TheCopyKeepsTheCount_AndItsControllerExilesTheirOwn(string partition) =>
        Proof().Sweep(partition, Variant.Copy, ExileTopForPlaySpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Printed)]
    [InlineData(Announced)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Printed)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Announced)]
    public Task LastKnownInformation_EveryCard_ACounteredSpellExilesNothing(string partition) =>
        Proof().Sweep(partition, Variant.Plain, ExileTopForPlaySpellGame.CounteredThenCastAgain, output);

    // CR 614.6: Rest in Peace exiles the resolved spell; the spell itself gets no permission.
    [Theory]
    [InlineData("Reckless Impulse", "1R", 0, 2, Printed)]
    [InlineData("Commune with Lava", "2RR", 2, 2, Announced)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Printed)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Announced)]
    public async Task Replacement_RestInPeaceExilesTheResolvedSpell_WhichMayNotBePlayed(
        string name, string mana, int x, int cards, string partition)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.SetTurn(game.Alice);
        var top = game.Alice.Zones.Library.GetCards().OfType<Card>().Take(cards).ToList();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (x > 0) game.Script(game.Alice).QueueX(x);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Exile);
        spell.RuntimeExileCastAllowedCaster.Should().BeNull();
        game.Alice.Zones.Exile.GetCards().Should().Contain(top);
        top.Should().OnlyContain(c => ReferenceEquals(c.RuntimeExileCastAllowedCaster, game.Alice));
    }
}
