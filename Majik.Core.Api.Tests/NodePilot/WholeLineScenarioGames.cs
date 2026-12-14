using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>
/// L11 criterion 5 (line-shape proof design, section 11): the <c>tap-for-mana</c> whole-line pilot.
/// Baseline is the per-card theory. <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are generated (4.6): the same game of
/// every card, seated by <see cref="Table"/> as the node pilot seats its own. <c>LastKnownInformation</c> and
/// <c>Replacement</c> need knowledge of the line. Tap for mana uses
/// <see cref="ProofForm.PerCardGames"/> until step L16.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WholeLineScenarioGames(ITestOutputHelper output)
{
    private const string Mana = "line.tap-for-mana";

    [Fact]
    [ProvesFamily(Mana, Scenario.ControlChange)]
    public Task TapForMana_EveryCard_ControlledByAPlayerWhoDoesNotOwnIt() =>
        Sweep(TapForManaLinesInAGameTests.Family, Variant.ControlChange, TapForManaLinesInAGameTests.Plays);

    [Fact]
    [ProvesFamily(Mana, Scenario.ThreeSeats)]
    public Task TapForMana_EveryCard_AtThreeSeats() =>
        Sweep(TapForManaLinesInAGameTests.Family, Variant.ThreeSeats, TapForManaLinesInAGameTests.Plays);

    [Fact]
    [ProvesFamily(Mana, Scenario.Copy)]
    public Task TapForMana_EveryCard_AsATokenCopy() =>
        Sweep(TapForManaLinesInAGameTests.Family, Variant.Copy, TapForManaLinesInAGameTests.Plays);

    /// <summary>CR 614.1a: Damping Sphere replaces what a land tapped for two or more mana produces.</summary>
    [Fact]
    [ProvesFamily(Mana, Scenario.Replacement)]
    public async Task TapForMana_TheManaAReplacementEffectChanges_IsWhatIsAdded()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, "Damping Sphere");
        var land = (Core.Cards.Permanent)game.Place(game.Alice, "Azorius Chancery");
        var ability = land.Abilities.OfType<ManaAbility>().Single();

        (await game.ActAsync(game.Alice, new Core.Players.Agents.PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(Core.ValueObjects.ManaCost.Parse("C")),
            "the land produces {C} instead of {W}{U} (CR 614.1a)");
        land.IsTapped.Should().BeTrue();
    }

    private Task Sweep(WholeLineFamily family, Variant variant, Func<string, Variant, Task> play) =>
        ScenarioSweep.Run(family.Name, family.PlayedCards(), variant, play, output);
}
