using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// A group-granted trigger that waits or is on the stack is its own object (CR 113.7a, 603.3): a copy of the game, and a copy
/// of that copy, resolve it for the player it triggered for, whatever has happened to the grant.
/// </summary>
public sealed class GroupGrantedTriggerForkTests
{
    private static readonly TriggeredAbilityDef AttackCounter = new(new TriggerDef.AttacksSelf(),
        new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, 1));

    private static Permanent Granter(TestGame table, Player player) => (Permanent)table.Place(player,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Captain", "{2}{R}", 1, 1)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other),
                new LayerPart.Abilities(AbilityChange.Add(AttackCounter))))).Build(), player));

    private static SandboxGame Fork(IReadOnlyList<Player> seats, Majik.Core.Stack.Stack? stack) =>
        SandboxGame.From(seats, new GameRandom(1), _ => new DeterministicBotAgent(), liveStack: stack);

    private static async Task Settle(SandboxGame fork)
    {
        using (fork.Driver.Open())
            for (var round = 0; round < 8 && fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount > 0; round++)
                await fork.Driver.PriorityRoundAsync();
    }

    private static string Fingerprint(Majik.Core.Game.Game game) => StateFingerprint.Of(game.Players,
        game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    public static TheoryData<bool, bool, string> Positions()
    {
        var data = new TheoryData<bool, bool, string>();
        foreach (var stacked in new[] { false, true })
            foreach (var supplied in new[] { false, true })
                foreach (var before in new[] { "standing", "granters left", "bearer stolen" })
                    data.Add(stacked, supplied, before);
        return data;
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task AWaitingOrStackedTriggerSurvivesAForkAndAForkOfTheFork(bool stacked, bool supplied, string before)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(103));
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        Permanent[] granters = [Granter(table, bob), Granter(table, bob)];
        var bear = (Permanent)table.Place(alice, "Grizzly Bears");
        table.CheckStateBasedActions();
        table.Game.BeginCombat(alice).DeclareAttackers([new((Creature)bear, bob)]);
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, bob));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(alice);
        if (before == "granters left")
            foreach (var granter in granters) table.Leave(granter, ZoneType.Graveyard);
        else if (before == "bearer stolen") table.Services.Effects.Register(ControlEffects.Gain(bear, bob));
        table.Services.Effects.SyncAbilityGrants();
        bear.Abilities.OfType<ITriggeredAbility>().Should().HaveCount(before == "granters left" ? 0 : 2);

        var taken = Fingerprint(table.Game);
        var fork = Fork(table.Players, supplied ? table.Services.Stack : null);
        var child = Fork(fork.Game.Players, supplied ? fork.State.Stack : null);
        var changed = Fork(fork.Game.Players, supplied ? fork.State.Stack : null);
        foreach (var copy in new[] { fork, child, changed })
        {
            Fingerprint(copy.Game).Should().Be(taken);
            var services = copy.Game.Services;
            var firings = (stacked ? services.Stack.GetAll().Cast<object>() : services.Triggers.WaitingOrDelayed)
                .OfType<TriggeredAbility>().ToList();
            firings.Should().HaveCount(2, "each granter gave its own trigger (CR 113.2c)");
            firings.Should().OnlyContain(f => ReferenceEquals(f.Source, copy.State.CardMap[bear.InstanceId])
                && f.Controller.Name == alice.Name, "the firing is the copy's own (CR 603.3a)");
        }

        // The grant ends in one copy only. Its triggers still resolve (CR 113.7a) and no other game sees the change.
        foreach (var granter in granters)
            if (granter.Zone == ZoneType.Battlefield)
                changed.Game.Services.Zones.MoveCardTo(changed.State.CardMap[granter.InstanceId], ZoneType.Graveyard);
        foreach (var copy in new[] { changed, fork, child })
        {
            if (!ReferenceEquals(copy, changed)) Fingerprint(copy.Game).Should().Be(taken);
            await Settle(copy);
            ((Permanent)copy.State.CardMap[bear.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        }
        Fingerprint(table.Game).Should().Be(taken);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        await table.ResolveAsync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Fingerprint(fork.Game).Should().Be(Fingerprint(table.Game));
        Fingerprint(child.Game).Should().Be(Fingerprint(table.Game));
    }

    // CR 400.7: the bearer that left is a new object, so its trigger resolves in every game and puts no counter.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABearerThatLeftGetsNothingInAFork(bool stacked)
    {
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        Granter(table, alice);
        var bear = (Permanent)table.Place(alice, "Grizzly Bears");
        table.CheckStateBasedActions();
        table.Game.BeginCombat(alice).DeclareAttackers([new((Creature)bear, bob)]);
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, bob));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(alice);
        table.Leave(bear, ZoneType.Exile);
        table.Services.Zones.MoveCardTo(bear, ZoneType.Battlefield);

        var fork = Fork(table.Players, table.Services.Stack);
        (fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount).Should().Be(1);
        await Settle(fork);

        var copy = (Permanent)fork.State.CardMap[bear.InstanceId];
        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        copy.Abilities.OfType<ITriggeredAbility>().Should().ContainSingle("the new object has the grant");
    }

    // The unresolved firing of a copy reaches nothing of the game it was copied from.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForkedFiringSharesNoObjectWithItsParent(bool stacked)
    {
        using var table = new TestGame();
        var (alice, bob) = (table.Alice, table.Bob);
        Granter(table, alice);
        var bear = (Permanent)table.Place(alice, "Grizzly Bears");
        table.CheckStateBasedActions();
        table.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bear, bob));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(alice);

        var fork = Fork(table.Players, table.Services.Stack);

        (fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount).Should().Be(1);
        var graph = GameGraph.Of(fork.Game);
        graph.Paths.Remove(HeldTargets.None); // immutable, empty singleton
        graph.SharedWith(GameGraph.Of(table.Game)).Should().BeEmpty();
    }
}
