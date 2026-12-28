using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    /// <summary>CR 603.3b, 702.35a, 608.2h. The madness ability and the reflexive one wait together. The discarded card cast
    /// first, or declined and put into the graveyard, keeps the mana value it was discarded with.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMadnessCardThatLeavesExileFirstStillSetsTheDamage(bool cast)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var temper = game.Place(game.Alice, "Fiery Temper", ZoneType.Hand);
        var target = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var spell = game.Place(game.Alice, "Fiery Encore", ZoneType.Hand);
        var script = game.Script(game.Alice);
        // The last listed is put on top and resolves first (CR 603.3b).
        script.QueueTriggerOrder(waiting => [.. waiting.OrderBy(t => t is TriggeredAbility { IsReflexive: true } ? 0 : 1)]);
        script.QueueMode(cast ? 0 : 1);
        script.OtherTargets = request => request.LegalCandidates.Contains(target) && request.Effect is EffectDef.DealDamage
            ? [target] : [game.Bob];
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRRRRR");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, temper.Zone);
        Assert.Equal(3, target.MarkedDamage);
        Assert.Equal(cast ? 17 : 20, game.Bob.LifeTotal);
    }

    /// <summary>CR 800.4a. The player who left controls no waiting ability, and nobody else is asked for its target.</summary>
    [Fact]
    public async Task ThePlayerWhoLeavesTakesTheWaitingTriggerAlong()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = Install(game);
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));
        await ResolveActivation(game);
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(0, ring.Counters.Count(Majik.Core.Counters.CounterType.Charge));
        Assert.All(game.Players, player => Assert.Empty(game.Script(player).TargetRequestsSeen));
    }

    /// <summary>CR 113.7a, 603.12. The player who controlled the first ability controls the second, whoever has the source by then.</summary>
    [Fact]
    public async Task AControlChangeAfterTheActivationDoesNotMoveTheTrigger()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), carol: new());
        var source = Install(game);
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        var ring = (Permanent)game.Place(game.Carol, "Sol Ring");
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));
        source.Controller = game.Bob;
        game.Script(game.Alice).QueueTargets([ring]);

        await ResolveActivation(game);
        await CounterAbilityGame.PutPending(game, game.Alice);

        Assert.Same(game.Alice, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Controller);
        await game.ResolveAsync();
        Assert.Equal(2, ring.Counters.Count(Majik.Core.Counters.CounterType.Charge));
    }
}
