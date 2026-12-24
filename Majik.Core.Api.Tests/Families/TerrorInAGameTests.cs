using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Destroy target nonartifact, nonblack creature. It can't be regenerated." (CR 115.1, 601.2c, 608.2b,
/// 701.19) on the printed card, built from its definition.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TerrorInAGameTests
{
    [Fact]
    public async Task ItCanTargetNeitherABlackCreatureNorAnArtifactCreatureNorAnotherPermanent()
    {
        using var game = Two();
        var legal = game.Place(game.Bob, "Grizzly Bears");
        var colorless = game.Place(game.Bob, "Eldrazi Mimic");
        var black = game.Place(game.Bob, "Walking Corpse");
        var artifact = game.Place(game.Bob, "Ornithopter");
        var land = game.Place(game.Bob, "Island");
        ((Permanent)legal).AddRegenerationShield();
        IReadOnlyList<object>? offered = null;
        game.Script(game.Alice).OtherTargets = request => { offered = request.LegalCandidates; return [legal]; };

        await Cast(game);

        Assert.NotNull(offered);
        Assert.Contains(legal, offered);
        Assert.Contains(colorless, offered);
        Assert.DoesNotContain(black, offered);
        Assert.DoesNotContain(artifact, offered);
        Assert.DoesNotContain(land, offered);
        Assert.Equal(ZoneType.Graveyard, legal.Zone);
    }

    // CR 608.2b: the target left before the spell resolved.
    [Fact]
    public async Task ATargetThatLeftIsNotDestroyed()
    {
        using var game = Two();
        var creature = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([creature]);
        var terror = game.Place(game.Alice, "Terror", ZoneType.Hand);
        game.AddMana(game.Alice, "BC");
        Assert.True(await game.CastAsync(game.Alice, terror));

        game.Leave(creature, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, creature.Zone);
    }

    private static async Task Cast(TestGame game)
    {
        var terror = game.Place(game.Alice, "Terror", ZoneType.Hand);
        game.AddMana(game.Alice, "BC");
        Assert.True(await game.CastAsync(game.Alice, terror));
        await game.ResolveAsync();
    }

    private static TestGame Two() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
}
