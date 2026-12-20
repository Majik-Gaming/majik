using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class YevaInAGameTests
{
    [Fact]
    public async Task ACopyOfTheGameAndItsNestedForkUseTheirOwnCurrentSourceController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var yeva = (Permanent)game.Place(game.Alice, Yeva);
        var first = game.Place(game.Alice, Bear, ZoneType.Hand);
        var other = game.Place(game.Carol, Bear, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Carol, "1G");

        var copy = Fork(game.Players, game.Services);
        var sibling = Fork(game.Players, game.Services);
        using (copy.Driver.Open())
        {
            var alice = copy.State.PlayerFor(game.Alice);
            var carol = copy.State.PlayerFor(game.Carol);
            copy.Driver.SetPosition(copy.State.PlayerFor(game.Bob), 2, StepStateType.Upkeep);
            CopyOffers(copy, alice, first).Should().BeTrue();
            CopyOffers(copy, carol, other).Should().BeFalse();
            var source = (Permanent)copy.State.CardMap[yeva.InstanceId];
            copy.Game.Services.Effects.Register(ControlEffects.Gain(source, carol));
            CopyOffers(copy, alice, first).Should().BeFalse();
            CopyOffers(copy, carol, other).Should().BeTrue();

            var nested = Fork(copy.Game.Players, copy.Game.Services);
            using (nested.Driver.Open())
            {
                var nestedCarol = nested.State.PlayerFor(carol);
                nested.Driver.SetPosition(nested.State.PlayerFor(copy.State.PlayerFor(game.Bob)), 2, StepStateType.Upkeep);
                CopyOffers(nested, nestedCarol, other).Should().BeTrue();
                var nestedSource = nested.State.CardMap[yeva.InstanceId];
                nested.Game.Services.Zones.MoveCard(nestedSource, ZoneType.Battlefield, ZoneType.Graveyard);
                CopyOffers(nested, nestedCarol, other).Should().BeFalse();
                var nestedBear = nested.State.CardMap[other.InstanceId];
                (await nested.Driver.ActAsync(nestedCarol, new PriorityAction.CastSpell(nestedBear, []))).Should().BeFalse();
            }

            var copiedBear = copy.State.CardMap[other.InstanceId];
            (await copy.Driver.ActAsync(carol, new PriorityAction.CastSpell(copiedBear, []))).Should().BeTrue();
            copiedBear.Zone.Should().Be(ZoneType.Stack);
            carol.ManaPool.IsEmpty.Should().BeTrue();
        }

        using (sibling.Driver.Open())
        {
            sibling.Driver.SetPosition(sibling.State.PlayerFor(game.Bob), 2, StepStateType.Upkeep);
            CopyOffers(sibling, sibling.State.PlayerFor(game.Alice), first).Should().BeTrue();
            CopyOffers(sibling, sibling.State.PlayerFor(game.Carol), other).Should().BeFalse();
        }
        Offered(game, game.Alice, first).Should().BeTrue();
        Offered(game, game.Carol, other).Should().BeFalse();

        static SandboxGame Fork(IReadOnlyList<Player> players, GameServices services) =>
            SandboxGame.From(players, new GameRandom(3), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, services.Cards);

        static bool CopyOffers(SandboxGame sandbox, Player caster, ICard card) =>
            PriorityLegalActions.Build(sandbox.Driver.ContextFor(caster), sandbox.Game.Services.Effects)
                .CastableCardIds.Contains(card.InstanceId);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayReconstructsTheLiveGrantAndItsPaidOpponentTurnCast(int seats)
    {
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(34891));
            var caster = new Seat(Hand: [Bear], Battlefield: [Yeva, "Forest", "Forest"]);
            return seats == 2 ? LiveTable.Create(caster, new Seat()) : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        var bear = live.In(live.Alice, ZoneType.Hand, Bear);
        live.KeepOpeningHands = true;
        var saves = new List<(GameSnapshot Snapshot, string State)>();
        var sent = false;
        live.Observe = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saves.Count == 0 && facade.CurrentPhase == StepStateType.Upkeep && facade.ActivePlayerId != live.Alice.Id)
            {
                prompt.LegalActions!.CastableCardIds.Should().Contain(bear.InstanceId);
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
            else if (saves.Count == 1 && facade.LiveStack.Top is Spell spell && spell.Card.InstanceId == bear.InstanceId)
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };
        await live.RunAsync(_ =>
        {
            if (sent || saves.Count != 1) return null;
            sent = true;
            return LiveTable.Cast(bear);
        }, firstPlayerSlot: seats - 1);
        live.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        bear.Zone.Should().Be(ZoneType.Battlefield);

        var (before, state) = saves[0];
        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(before))!;
        using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(state);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var player = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending);
        await replay.SubmitAsync(LiveTable.Cast(bear) with { PlayerId = player.Id }).WaitAsync(HangGuard.Bound);
        while (replay.LiveStack.Top is not Spell)
        {
            var payment = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            payment.ExpectedKinds.Should().Contain(nameof(ChooseManaCommand));
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = payment.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Fingerprint(replay).Should().Be(saves[1].State);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
    }
}
