using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedTapManaInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ThePaymentQuoteCanBeReplayedOrCancelled(int seats, bool cancel)
    {
        const int seed = 49;
        var amount = seats == 2 ? 1 : 2;
        var price = string.Concat(Enumerable.Repeat("{U}", amount));
        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var start = new Seat(Battlefield: seats == 2 ? ["Grizzly Bears", "Grizzly Bears"]
                : ["Grizzly Bears", "Grizzly Bears", BeaconManaInAGameTests.Beacon]);
            var facade = (seats == 2 ? LiveTable.Create(start, new())
                : LiveTable.Create(start, new(), new(), new())).Facade;
            if (seats == 2)
                facade.Place(facade.Alice, DefinitionBuild.Build(Fixture(), facade.Alice), ZoneType.Battlefield);
            var spell = CardDefinition.Artifact("Payment fixture", price).Build();
            facade.Place(facade.Alice, DefinitionBuild.Build(spell, facade.Alice), ZoneType.Hand);
            return facade;
        }

        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed)).WaitAsync(HangGuard.Bound);
        var offer = await Next(prompts.Reader);
        while (offer.ManaPayment is null)
        {
            if (offer.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
            {
                var bears = live.Alice.Zones.Battlefield.CardsView.Where(c => c.Name == "Grizzly Bears").ToArray();
                await Answer(live, offer, new DeclareAttackersCommand(
                    [new(bears[0].InstanceId, live.Bob.Id), new(bears[1].InstanceId, live.Seats[seats == 2 ? 1 : 2].Id)]));
            }
            else
            {
                var command = live.CurrentPhase == StepStateType.PostCombatMain && offer.PlayerId == live.Alice.Id
                    && offer.LegalActions is not null
                    ? LiveTable.Cast(live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Payment fixture"))
                    : SnapshotReplayTests.NextCommand(live, offer);
                await Answer(live, offer, command);
            }
            offer = await Next(prompts.Reader);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(p =>
            {
                if (p.ManaPayment is not null) replayPrompts.Writer.TryWrite(p);
            })).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(replayPrompts.Reader);
        var originalResult = await Finish(live, offer, prompts.Reader);
        // After the saved payment prompt, also observe the replay's other prompts.
        using var resume = replay.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
        Assert.Equal(originalResult, await Finish(replay, restoredOffer, replayPrompts.Reader));

        async Task<string> Finish(GameFacade game, PromptDto prompt, ChannelReader<PromptDto> reader)
        {
            var quote = Assert.IsType<ManaPaymentViewDto>(prompt.ManaPayment);
            Assert.Equal(price, quote.TotalCost);
            Assert.True(quote.AutoPayAvailable);
            var source = Assert.IsAssignableFrom<Permanent>(
                game.Alice.Zones.Battlefield.CardsView.Single(c =>
                    c.Name == (seats == 2 ? FixtureName : BeaconManaInAGameTests.Beacon)));
            var selected = Assert.Single(quote.Abilities!, a => a.PermanentId == source.InstanceId && a.Produces == price);
            Assert.False(source.IsTapped);
            Assert.True(game.Alice.ManaPool.IsEmpty);
            GameCommand choice = cancel ? new CancelCastCommand()
                : new ChooseManaCommand([], Plan: new PaymentPlanDto([new(selected.PermanentId, selected.Ability)]));
            await Answer(game, prompt, choice);
            prompt = await Next(reader);
            while (!game.LiveStack.IsEmpty)
            {
                await Answer(game, prompt, new PassPriorityCommand());
                prompt = await Next(reader);
            }
            Assert.Equal(!cancel, source.IsTapped);
            Assert.Contains((cancel ? game.Alice.Zones.Hand : game.Alice.Zones.Battlefield).CardsView,
                c => c.Name == "Payment fixture");
            Assert.True(game.Alice.ManaPool.IsEmpty);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task CopiedSourceAndForkReadTheForkedPlayersAttackHistory()
    {
        using var game = Table(4);
        var you = game.Alice;
        var original = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature(FixtureName, "{0}", 0, 2)
                .WithAbility(new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())))
                .Build(), game.Bob));
        game.Script(you).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(you, "Clone");
        await game.ResolveAsync();
        copy.ClearSummoningSickness();
        QueueAttacks(game, you, 2);

        SandboxGame? fork = null;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            fork = SandboxGame.From(game.Players, new GameRandom(49), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.False(copy.IsTapped);
            Assert.True(you.ManaPool.IsEmpty);
            var blue = copy.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Blue == 2);
            return new PriorityAction.ActivateManaAbility(copy, blue);
        });

        await game.RunTurnAsync(you);

        Assert.NotNull(fork);
        using (fork.Driver.Open())
        {
            var forkedYou = fork.Game.Players[0];
            fork.Driver.SetPosition(forkedYou, 2, StepStateType.PostCombatMain);
            var forkedCopy = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[copy.InstanceId]);
            var green = forkedCopy.EffectiveAbilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Green == 2);
            Assert.Same(forkedCopy, green.Source);
            Assert.True(await fork.Driver.ActAsync(forkedYou, new PriorityAction.ActivateManaAbility(forkedCopy, green)));
            Assert.Equal(2, forkedYou.ManaPool.Green);
        }
        Assert.True(copy.IsTapped);
        Assert.False(original.IsTapped);
        Assert.All(original.Abilities.OfType<ManaAbility>(), a => Assert.True(a.ManaGenerated.IsZero));
    }
}
