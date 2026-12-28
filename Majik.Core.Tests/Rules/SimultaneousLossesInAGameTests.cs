using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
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
        var borrowedByBob = (Permanent)game.Place(game.Alice, "Silvercoat Lion");
        var borrowedByCarol = (Permanent)game.Place(dave, "Centaur Courser");
        borrowedByBob.ChangeController(game.Bob);
        borrowedByCarol.ChangeController(game.Carol);
        var dying = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var artist = game.Place(game.Alice, "Blood Artist");
        game.Script(game.Alice).QueueTargets([dave]);
        Fx.DealDamage(dying, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        Fx.LoseLife(game.Carol, game.Carol.LifeTotal);

        var moves = game.Record<CardMovedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var trace = new List<string>();
        var bus = game.Services.EventBus;
        bus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == dying)
            {
                trace.Add("death");
                AssertBothLost();
            }
            if (move.Card == bobs || move.Card == carols)
            {
                trace.Add($"owned:{move.ToZone}");
                AssertBothLost();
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
            AssertBothLost();
        });

        await game.ResolveAsync();

        trace.Should().Equal("death", "owned:None", "owned:None", "borrowed:Exile", "borrowed:Exile",
            "priority", "loss", "loss");
        var owned = moves.Where(move => move.Card == bobs || move.Card == carols).ToArray();
        owned[0].Simultaneous.Should().NotBeNull();
        owned.Should().OnlyContain(move => move.Simultaneous == owned[0].Simultaneous);
        var exiled = moves.Where(move => move.ToZone == ZoneType.Exile).ToArray();
        exiled[0].Simultaneous.Should().NotBeNull();
        exiled.Should().HaveCount(2).And.OnlyContain(move => move.Simultaneous == exiled[0].Simultaneous);
        firings.Should().ContainSingle(e => e.Ability.Source == artist);
        game.Alice.LifeTotal.Should().Be(21);
        dave.LifeTotal.Should().Be(19);

        void AssertBothLost()
        {
            game.Bob.HasLost.Should().BeTrue();
            game.Carol.HasLost.Should().BeTrue();
            dying.Zone.Should().Be(ZoneType.Graveyard);
            game.Game.Departures.Select(d => d.Order).Should().Equal(1, 1);
        }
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
        var trigger = new TriggeredAbility(source, game.Alice,
            new EventTriggerCondition<PlayerLostEvent>((loss, _) =>
            {
                seen.Add(loss.Player.Id);
                source.IsPresentOnBattlefield.Should().BeTrue();
                return true;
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
}
