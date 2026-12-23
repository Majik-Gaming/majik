using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>Eternal Thirst gives its creature "Whenever a creature an opponent controls dies": "an opponent" is one of the
/// bearer's controller (CR 113.8, 102.2), and a bearer dying at the same time still sees it (CR 603.10a).</summary>
[Trait("NotAGuard", "Real games of one granted death trigger")]
public sealed class AttachedGrantedDeathTriggerTests
{
    private static Permanent Bear(TestGame game, Player owner) => (Permanent)game.Place(owner, "Grizzly Bears");

    private static Permanent Thirst(TestGame game, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, "Eternal Thirst");
        using (game.Game.EnterScope()) aura.AttachTo(host);
        game.CheckStateBasedActions();
        game.Services.Effects.SyncAbilityGrants();
        return aura;
    }

    [Fact]
    [ThreeSeatProof("Eternal Thirst", 2, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsCreatureDyingCountsAndTheBearersControllersOwnDoesNot()
    {
        using var game = new TestGame(carol: new());
        var host = Bear(game, game.Alice);
        var ally = Bear(game, game.Alice);
        var theirs = Bear(game, game.Carol);
        Thirst(game, host);

        game.Leave(ally, ZoneType.Graveyard);
        await game.ResolveAsync();
        host.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "its controller's creature is no opponent's");

        game.Leave(theirs, ZoneType.Graveyard);
        await game.ResolveAsync();
        host.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task OnAnotherPlayersCreatureTheOpponentIsThatPlayers()
    {
        using var game = new TestGame(carol: new());
        var host = Bear(game, game.Bob);
        var casters = Bear(game, game.Alice);
        Thirst(game, host);

        game.Leave(casters, ZoneType.Graveyard);
        await game.ResolveAsync();

        host.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, "the Aura's controller is the bearer's opponent");
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ABearerThatDiesAtTheSameTimeStillSeesTheDeath(bool withTheOthers, int expected)
    {
        using var game = new TestGame(carol: new());
        var host = Bear(game, game.Alice);
        var theirs = Bear(game, game.Carol);
        Thirst(game, host);
        var fired = 0;
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(_ => fired++);

        using (game.Game.EnterScope())
        {
            var dying = withTheOthers ? new[] { host, theirs } : [host];
            foreach (var creature in dying) ((Creature)creature).TakeDamage(2);
        }
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        host.Zone.Should().Be(ZoneType.Graveyard);
        fired.Should().Be(expected);
    }
}
