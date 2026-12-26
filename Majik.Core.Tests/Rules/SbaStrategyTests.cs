using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Rules.Sba;
using Majik.Core.Rules.Sba.Checks;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Rules;

/// <summary>
/// Locks the strategy contract introduced in Phase 2 slice 3 (SBA
/// refactor): the coordinator iterates an injectable list of
/// IStateBasedActionCheck instances, defaults to the CR 704.5 ordering,
/// and lets callers swap or extend the list.
/// </summary>
public class SbaStrategyTests
{
    private readonly TestGame _game = new();
    [Fact]
    public void DefaultChecks_AreInRule704Order()
    {
        var sba = _game.Services.StateBasedActions;

        sba.Checks.Select(c => c.Name).Should().Equal(
            "PlayerLife",
            "CommanderDamage",
            "CommanderReturn",
            "CounterCancellation",
            "TokensCeaseToExist",
            "AttachmentLegality",
            "Roles",
            "BattleDestroyed",
            "SagaSacrificed",
            "DungeonCompleted",
            "SpellWithNoCard",
            "CreatureDeath",
            "PlaneswalkerDeath",
            "LegendRule",
            Majik.Core.Keywords.SpeedRules.Start);
    }

    [Fact]
    public void CustomChecks_AreUsed_WhenSupplied()
    {
        var marker = new MarkerCheck();
        var sba = Coordinator(_game, [marker]);

        sba.CheckStateBasedActions(new[] { _game.Alice }, Array.Empty<ICard>());

        marker.Invocations.Should().Be(1, "the loop quiesces after one no-op pass");
        sba.Checks.Should().ContainSingle().Which.Should().BeSameAs(marker);
    }

    // CR 704.8: reversing the collectors cannot alter the outcome or the departed object's counters.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryOrderDoesNotAffectDeathOrCancellation(bool reverse)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        game.SetTurn(game.Bob);
        var wolf = (Permanent)game.Place(game.Alice, "Young Wolf");
        var original = wolf.Ref;
        CountersService.Add(wolf, CounterType.PlusOnePlusOne);
        CountersService.Add(wolf, CounterType.MinusOneMinusOne, 3);
        var checks = StateBasedActions.DefaultChecks();
        var actions = Coordinator(game, reverse ? checks.Reverse() : checks);

        (await actions.CheckStateBasedActionsAsync(game.Players)).Should().BeTrue();
        await game.ResolveAsync();

        wolf.Zone.Should().Be(ZoneType.Graveyard);
        game.Game.LastKnown(original)!.Status.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    private static StateBasedActions Coordinator(TestGame game, IEnumerable<IStateBasedActionCheck> checks) =>
        new(game.Services.EventBus, game.Services.Zones, game.Services.Triggers, game.Services.Replacements, checks);

    private sealed class MarkerCheck : IStateBasedActionCheck
    {
        public string Name => "Marker";
        public int Invocations { get; private set; }
        public void Find(SbaContext ctx) => Invocations++;
    }
}
