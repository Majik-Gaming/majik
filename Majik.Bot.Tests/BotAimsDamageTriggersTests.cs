using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 603.3d — the bot chooses the target of its own entry damage: an opponent's creature or face, never itself
/// or its own permanent. Real games, the bot choosing.</summary>
public sealed class BotAimsDamageTriggersTests
{
    private static TestGame Table(string strategy)
    {
        var game = new TestGame();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        return game;
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task AnyTargetIsAnOpponentsCreatureOrFace(string strategy)
    {
        using var game = Table(strategy);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        var archer = (Permanent)game.Enter(game.Alice, "Skeleton Archer");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        mine.MarkedDamage.Should().Be(0);
        archer.MarkedDamage.Should().Be(0);
        ((20 - game.Bob.LifeTotal) + theirs.MarkedDamage).Should().Be(1);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task ATargetCreatureIsAnOpponents(string strategy)
    {
        using var game = Table(strategy);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        var kavu = (Permanent)game.Enter(game.Alice, "Flametongue Kavu");
        await game.ResolveAsync();

        theirs.Zone.Should().Be(Majik.Core.Zones.ZoneType.Graveyard);
        mine.Zone.Should().Be(Majik.Core.Zones.ZoneType.Battlefield);
        kavu.MarkedDamage.Should().Be(0);
    }
}
