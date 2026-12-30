using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Fatal Push in a real game: the target is any creature, and it is destroyed only if its mana value fits as the spell
/// resolves, 2 or less, or 4 or less once a permanent of the caster's has left the battlefield this turn (CR 608.2c).
/// </summary>
public sealed class FatalPushInAGameTests
{
    [Theory]
    [InlineData("{1}{G}", false, ZoneType.Graveyard)]
    [InlineData("{2}{G}", false, ZoneType.Battlefield)]
    [InlineData("{2}{G}{G}", true, ZoneType.Graveyard)]
    [InlineData("{3}{G}{G}", true, ZoneType.Battlefield)]
    [InlineData("{1}{G}", true, ZoneType.Graveyard)]
    public async Task DestroysThroughTheBoundThatApplies(string cost, bool revolt, ZoneType after)
    {
        using var game = new TestGame();
        var creature = Creature(game, game.Bob, cost);
        if (revolt) Lose(game, game.Alice);

        await Push(game, creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(after);
    }

    [Fact]
    public async Task AnOpponentsPermanentLeavingDoesNotRaiseTheBound()
    {
        using var game = new TestGame();
        var creature = Creature(game, game.Bob, "{2}{G}");
        Lose(game, game.Bob);

        await Push(game, creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task APermanentThatLeavesAfterTheCastRaisesTheBound()
    {
        // CR 608.2h: asked as the spell resolves.
        using var game = new TestGame();
        var creature = Creature(game, game.Bob, "{2}{G}{G}");

        await Push(game, creature);
        Lose(game, game.Alice);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ATargetThatLeftIsLeftAlone()
    {
        // CR 608.2b
        using var game = new TestGame();
        var creature = Creature(game, game.Bob, "{1}{G}");
        Lose(game, game.Alice);

        await Push(game, creature);
        game.Leave(creature, ZoneType.Hand);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task TheNextTurnForgetsThePermanentsThatLeft()
    {
        using var game = new TestGame(bob: new(Deck: ["Forest"]));
        var creature = Creature(game, game.Bob, "{3}{G}");
        Lose(game, game.Alice);
        await game.RunTurnAsync(game.Bob);

        await Push(game, creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task Push(TestGame game, Permanent target)
    {
        var push = game.Place(game.Alice, "Fatal Push", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, push, target)).Should().BeTrue();
    }

    private static void Lose(TestGame game, Player player) =>
        game.Leave(game.Place(player, "Ornithopter"), ZoneType.Graveyard);

    private static Creature Creature(TestGame game, Player owner, string cost) =>
        game.Place(owner, new Creature("Bystander", cost, 1, 1));
}
