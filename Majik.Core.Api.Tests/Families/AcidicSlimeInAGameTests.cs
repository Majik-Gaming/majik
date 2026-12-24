using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"destroy target artifact, enchantment, or land" (CR 115.1, 603.3d, 608.2b) on the printed card, built from
/// its definition.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class AcidicSlimeInAGameTests
{
    private const string Name = "Acidic Slime";

    [Fact]
    public async Task ItOffersArtifactsEnchantmentsAndLandsAndNoCreature()
    {
        using var game = Two();
        var artifact = game.Place(game.Bob, "Darksteel Ingot");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        var land = game.Place(game.Bob, "Island");
        var creature = game.Place(game.Bob, "Grizzly Bears");
        IReadOnlyList<object>? offered = null;
        game.Script(game.Alice).OtherTargets = request => { offered = request.LegalCandidates; return [enchantment]; };

        game.Enter(game.Alice, Name);
        await game.ResolveAsync();

        Assert.NotNull(offered);
        Assert.Contains(artifact, offered);
        Assert.Contains(enchantment, offered);
        Assert.Contains(land, offered);
        Assert.DoesNotContain(creature, offered);
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield), (artifact.Zone, land.Zone));
    }

    [Theory]
    [InlineData("Ornithopter")]
    [InlineData("Island")]
    public async Task TheChosenArtifactOrLandIsDestroyed(string victim)
    {
        using var game = Two();
        var chosen = game.Place(game.Bob, victim);
        game.Script(game.Alice).QueueTargets([chosen]);

        game.Enter(game.Alice, Name);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, chosen.Zone);
    }

    // CR 608.2b: the target left before the trigger resolved.
    [Fact]
    public async Task ATargetThatLeftIsNotDestroyed()
    {
        using var game = Two();
        var land = game.Place(game.Bob, "Island");
        game.Script(game.Alice).QueueTargets([land]);
        game.Enter(game.Alice, Name);
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

        game.Leave(land, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, land.Zone);
    }

    private static TestGame Two() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));

    // CR 603.3d: the trigger must take a target, its controller's own when that is all there is.
    [Fact]
    public async Task WithOnlyItsControllersLandThatLandIsDestroyed()
    {
        using var game = Two();
        var land = game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueTargets([land]);

        game.Enter(game.Alice, Name);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
    }
}
