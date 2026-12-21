using System.Text.Json;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class MyriadSaveReplayTests
{
    private const string Patrol = "Wyrm's Crossing Patrol";
    private const string BobWalker = "Jace Beleren";
    private const string CarolWalker = "Chandra, Torch of Defiance";

    private static LiveTable Position() => LiveTable.Create(
        new Seat(Battlefield: [Patrol]), new Seat(Battlefield: [BobWalker]),
        new Seat(Battlefield: [CarolWalker]), new Seat());

    [Theory]
    [InlineData(StepStateType.DeclareBlockers)]
    [InlineData(StepStateType.PostCombatMain)]
    public async Task FourSeatPromptsAndSaveReplayKeepTheSameAttackAndExile(StepStateType checkpoint)
    {
        var table = Position();
        using var facade = table.Facade;
        var patrol = table.In(table.Alice, ZoneType.Battlefield, Patrol);
        var bobWalker = table.In(table.Bob, ZoneType.Battlefield, BobWalker);
        var carolWalker = table.In(table.Carol, ZoneType.Battlefield, CarolWalker);
        var dave = facade.Seats[3];
        table.AttackAnswer = p => p.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(patrol.InstanceId, bobWalker.InstanceId)]) : null;
        table.ChoiceAnswer = p =>
        {
            var choice = Assert.IsType<ChoiceViewDto>(p.ChoiceView);
            Assert.Equal(table.Alice.Id, p.PlayerId);
            Assert.Equal("PickOne", choice.Kind);
            Assert.Equal(new[] { table.Carol.Id, carolWalker.InstanceId }, p.ChoiceOptions!.Select(o => o.Id));
            return new ChoiceCommand(choice.Kind, [carolWalker.InstanceId]);
        };
        var asked = new List<string>();
        GameSnapshot? snapshot = null;
        table.Observe = p =>
        {
            if (p.YesNoView is { } may && may.Question.Contains("myriad", StringComparison.Ordinal))
            {
                Assert.Equal(table.Alice.Id, p.PlayerId);
                asked.Add(may.Question);
                table.YesNoAnswer = may.Question.Contains(table.Carol.Name, StringComparison.Ordinal);
            }
            if (p.PlayerId == table.Alice.Id && facade.CurrentPhase == checkpoint
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                snapshot ??= facade.SaveSnapshot();
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Collection(asked, q => Assert.Contains(table.Carol.Name, q), q => Assert.Contains(dave.Name, q));
        Assert.Single(table.Prompts, p => p.ChoiceView?.Kind == "PickOne");
        Assert.NotNull(snapshot);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);

        var rebuiltLog = restored.SaveSnapshot().Log;
        Assert.Equal(saved.Log.Select(a => a.Command.GetType()), rebuiltLog.Select(a => a.Command.GetType()));
        Assert.Equal(new[] { true, false }, rebuiltLog.Select(a => a.Command).OfType<ChooseYesNoCommand>().Select(c => c.Answer));
        var copies = restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsToken).ToList();
        if (checkpoint == StepStateType.DeclareBlockers)
        {
            var copy = Assert.Single(copies);
            Assert.Equal(Patrol, copy.Name);
            Assert.True(copy.IsTapped);
            var walker = restored.Seats[2].Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == CarolWalker);
            var attack = Assert.IsType<Attack>(restored.Game.Combat!.AttackOf(copy));
            Assert.False(attack.Declared);
            Assert.Equal(AttackTarget.Planeswalker(walker), attack.Target);
            Assert.IsType<DelayedTriggeredAbility>(Assert.Single(restored.Services.Triggers.WaitingOrDelayed));
        }
        else
        {
            Assert.Empty(copies);
            Assert.Empty(restored.Services.Triggers.WaitingOrDelayed);
        }
    }

    [Fact]
    public async Task HeuristicBotAcceptsAndChoosesAnAllowedDefender()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        using var table = new TestGame(deck, deck, deck);
        var alice = table.Alice;
        var patrol = table.Place(alice, Patrol);
        table.Place(table.Bob, new Planeswalker(BobWalker, "", 5));
        table.Place(table.Carol, new Planeswalker(CarolWalker, "", 5));
        table.SetAgent(alice, new BotPlayerAgent(alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1)));
        var declarations = table.Record<CreatureAttacksEvent>();
        var moves = table.Record<CardMovedEvent>();
        Guid? copyDefender = null;
        table.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true } token)
                copyDefender = table.Game.Combat?.AttackOf(token)?.Target.DefendingPlayer;
        });

        await table.PlayOnAsync(alice, turn: 2, lastTurn: 2);

        var original = Assert.Single(declarations);
        Assert.Same(patrol, original.Attacker);
        Assert.Equal(table.Players.Single(p => p != alice && p != original.DefendingPlayer).Id, copyDefender);
        Assert.Single(moves, e => e.ToZone == ZoneType.Exile && e.Card.Name == Patrol);
    }
}
