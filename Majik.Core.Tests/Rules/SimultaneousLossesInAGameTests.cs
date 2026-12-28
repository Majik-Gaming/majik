using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class SimultaneousLossesInAGameTests
{
    // CR 603.10a, 704.3, 800.4a: first the death, then the departure stages of both losers.
    [Fact]
    public async Task TwoLosersTakeTheirOwnedObjectsBeforeEitherExilesWhatTheyStillControl()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        game.SetTurn(game.Bob);
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Hill Giant");
        bobs.ChangeController(game.Carol);
        carols.ChangeController(game.Bob);
        var phasedOwned = (Permanent)game.Place(game.Carol, "Forest");
        phasedOwned.SetPhasedStatus(new(game.Carol.Id));
        var borrowedByBob = (Permanent)game.Place(game.Alice, "Silvercoat Lion");
        var borrowedByCarol = (Permanent)game.Place(dave, "Centaur Courser");
        borrowedByBob.ChangeController(game.Bob);
        borrowedByCarol.ChangeController(game.Carol);
        borrowedByCarol.SetPhasedStatus(new(game.Carol.Id));
        var returns = (Permanent)game.Place(dave, "Mountain");
        game.Services.Effects.Register(ControlEffects.Gain(returns, game.Carol));
        returns.SetPhasedStatus(new(game.Carol.Id));
        var dying = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var artist = game.Place(game.Alice, "Blood Artist");
        game.Script(game.Alice).QueueTargets([dave]);
        // CR 603.10a, 702.26b: it sees one of the two exiled permanents leave, not the one that is phased out.
        var watcher = (Permanent)game.Place(dave, "Memnite");
        var seenLeaving = new List<ICard>();
        var watch = new TriggeredAbility(watcher, dave, new EventTriggerCondition<CardMovedEvent>((move, _) =>
        {
            if (move.ToZone != ZoneType.Exile) return false;
            seenLeaving.Add(move.Card);
            return true;
        }, ZoneTriggerTiming.LookBack), effects: [new Effect("See it leave", _ => ValueTask.CompletedTask)]);
        watcher.AddAbility(watch);
        game.Services.Triggers.RegisterTriggeredAbility(watch);
        Fx.DealDamage(dying, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        Fx.LoseLife(game.Carol, game.Carol.LifeTotal);

        var moves = game.Record<CardMovedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var trace = new List<string>();
        var completeAtAnnouncement = new List<bool>();
        var bus = game.Services.EventBus;
        bus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == dying || move.Card == bobs || move.Card == carols)
            {
                trace.Add(move.Card == dying ? "death" : $"owned:{move.ToZone}");
                RecordDepartureView();
            }
            if (move.Card == borrowedByBob || move.Card == borrowedByCarol) trace.Add($"borrowed:{move.ToZone}");
        });
        bus.Subscribe<PriorityReceivedEvent>(e =>
        {
            if (e.Player == dave && trace.Count != 0 && !trace.Contains("loss"))
                trace.Add("priority");
        });
        bus.Subscribe<PlayerLostEvent>(_ =>
        {
            trace.Add("loss");
            RecordDepartureView();
        });

        await game.ResolveAsync();

        trace.Should().Equal("death", "owned:None", "owned:None", "borrowed:Exile", "borrowed:Exile",
            "priority", "loss", "loss");
        completeAtAnnouncement.Should().HaveCount(5).And.OnlyContain(complete => complete);
        phasedOwned.HasLeftTheGame.Should().BeTrue();
        moves.Should().NotContain(move => move.Card == phasedOwned || move.Card == returns);
        returns.IsPhasedOut.Should().BeTrue();
        returns.Controller.Should().Be(dave);
        var owned = moves.Where(move => move.Card == bobs || move.Card == carols).ToArray();
        owned[0].Simultaneous.Should().NotBeNull();
        owned.Should().OnlyContain(move => move.Simultaneous == owned[0].Simultaneous);
        var exiled = moves.Where(move => move.ToZone == ZoneType.Exile).ToArray();
        borrowedByCarol.Zone.Should().Be(ZoneType.Exile);
        exiled[0].Simultaneous.Should().NotBeNull();
        exiled.Should().HaveCount(2).And.OnlyContain(move => move.Simultaneous == exiled[0].Simultaneous);
        firings.Should().ContainSingle(e => e.Ability.Source == artist);
        firings.Should().ContainSingle(e => e.Ability.Source == watcher);
        seenLeaving.Should().Equal(borrowedByBob);
        game.Alice.LifeTotal.Should().Be(21);
        dave.LifeTotal.Should().Be(19);

        void RecordDepartureView() => completeAtAnnouncement.Add(game.Bob.HasLost && game.Carol.HasLost
            && dying.Zone == ZoneType.Graveyard
            && game.Game.Departures.Select(d => d.Order).SequenceEqual([1, 1]));
    }

    // CR 603.10f: the observer belongs to Bob, but its controller at the loss is Alice.
    [Fact]
    public async Task LossListenerLooksBackToItsSurvivingController()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Carol);
        var source = (Permanent)game.Place(game.Bob, "Hill Giant");
        source.ChangeController(game.Alice);
        var seen = new List<Guid>();
        var resolved = new List<Guid>();
        var trigger = new TriggeredAbility(source, game.Bob,
            new EventTriggerCondition<PlayerLostEvent>((loss, _) =>
            {
                seen.Add(loss.Player.Id);
                return source.IsPresentOnBattlefield;
            }),
            effects: [new Effect("Record the controller", rc =>
            {
                resolved.Add(rc.Controller.Id);
                return ValueTask.CompletedTask;
            })]);
        source.AddAbility(trigger);
        game.Services.Triggers.RegisterTriggeredAbility(trigger);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        Fx.LoseLife(game.Carol, game.Carol.LifeTotal);

        await game.ResolveAsync();

        source.HasLeftTheGame.Should().BeTrue();
        seen.Should().BeEquivalentTo(new[] { game.Bob.Id, game.Carol.Id });
        resolved.Should().Equal(game.Alice.Id, game.Alice.Id);
    }

    // CR 734.1, 800.4a: players leave after a cost is paid and before the next one, which cannot be paid. Every
    // departure is made again on the restored board, in its group, and one that ended the game removes nothing.
    [Theory]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [InlineData(3, false)]
    public async Task AReversedPaymentAppliesEachDepartureInItsGroup(int seats, bool together)
    {
        using var game = new TestGame(carol: new(), dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Bob, "Memnite");
        var paid = (Permanent)game.Place(game.Alice, "Ornithopter");
        var ability = new ActivatedAbility(source, game.Bob,
            costs: [AdditionalCost.Sacrifice(paid), AdditionalCost.Tap(source)]);
        source.AddAbility(ability);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        source.ClearSummoningSickness();
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Hill Giant");
        bobs.ChangeController(game.Carol);
        carols.ChangeController(game.Bob);
        var lentToBob = (Permanent)game.Place(game.Alice, "Silvercoat Lion");
        var lentToCarol = (Permanent)game.Place(game.Alice, "Centaur Courser");
        lentToBob.ChangeController(game.Bob);
        lentToCarol.ChangeController(game.Carol);
        var moves = game.Record<CardMovedEvent>();
        var losses = game.Record<PlayerLostEvent>();
        game.Services.EventBus.Subscribe<PermanentSacrificedEvent>(_ =>
        {
            if (together) game.Game.Leave([game.Bob, game.Carol], LeaveReason.Lost);
            else
            {
                game.Game.Leave(game.Bob, LeaveReason.Lost);
                game.Game.Leave(game.Carol, LeaveReason.Lost);
            }
        });

        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();

        paid.Zone.Should().Be(ZoneType.Battlefield);
        source.HasLeftTheGame.Should().BeTrue();
        bobs.HasLeftTheGame.Should().BeTrue();
        lentToBob.Zone.Should().Be(ZoneType.Exile);
        losses.Should().HaveCount(2);
        moves.Any(move => move.Card == carols && move.ToZone == ZoneType.Exile).Should().Be(!together);
        carols.HasLeftTheGame.Should().Be(seats > 3);
        lentToCarol.Zone.Should().Be(seats > 3 ? ZoneType.Exile : ZoneType.Battlefield);
        game.Game.Departures.Select(d => d.Order).Should().Equal(1, together ? 1 : 2);
    }
}
