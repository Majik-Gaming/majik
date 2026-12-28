using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    [Fact]
    public async Task SimultaneousLifelinkFiresOncePerSourceWithTheReplacedAmount()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var watcher = game.Place(alice, "Christine Chapel, Combat Medic");
        game.Place(alice, "Boon Reflection");
        var first = (Permanent)game.Place(alice, "Rhox Faithmender");
        var second = (Permanent)game.Place(alice, "Vampire Nighthawk");
        var changes = game.Record<LifeChangedEvent>();
        var pending = game.Services.Triggers.PendingCount;

        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            Fx.DealDamageFrom(first, game.Bob, 1);
            Fx.DealDamageFrom(second, game.Bob, 2);
        }

        var amounts = changes.Where(c => c.Player == alice).Select(c => c.NewLife - c.PreviousLife);
        Assert.Equal(new[] { 4, 8 }, amounts);
        Assert.Equal(new int?[] { 4, 8 }, game.Services.Triggers.QueuedSince(pending).OfType<TriggeredAbility>()
            .Where(t => t.Source == watcher).Select(t => t.TriggeringAmount));
        await game.ResolveAsync();
    }

    [Fact]
    public void AStandingReplacementThatLeavesBetweenGainsDoesNotReplaceTheSecond()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var doubler = game.Place(alice, "Boon Reflection");
        var first = game.Place(alice, "Vampire Nighthawk");
        var second = game.Place(alice, "Vampire Nighthawk");
        var changes = game.Record<LifeChangedEvent>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
        {
            if (change.Player == alice && doubler is Permanent { IsPresentOnBattlefield: true })
                game.Leave(doubler, ZoneType.Exile);
        });

        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            Fx.DealDamageFrom(first, game.Bob, 2);
            Fx.DealDamageFrom(second, game.Bob, 1);
        }

        Assert.Equal(new[] { 4, 1 }, changes.Where(c => c.Player == alice).Select(c => c.NewLife - c.PreviousLife));
    }

    [Fact]
    public void AForecastForkKeepsTheSameStandingRulesBoundToItsOwnCards()
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Boon Reflection");
        live.Place(live.Bob, "Tainted Remedy");
        var original = StateFingerprint.Of(live.Players, live.Services.Stack, 0);
        var fork = SandboxGame.From(live.Players, new GameRandom(7), _ => null!);
        var player = fork.State.Players.Single(p => p.Id == live.Alice.Id);
        var life = player.LifeTotal;

        Assert.Equal(-3, player.PreviewLifeGain(3));
        player.GainLife(3);

        Assert.Equal(life - 3, player.LifeTotal);
        Assert.Equal(original, StateFingerprint.Of(live.Players, live.Services.Stack, 0));
    }
}
