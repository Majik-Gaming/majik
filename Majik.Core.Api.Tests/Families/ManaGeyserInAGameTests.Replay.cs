using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ManaGeyserInAGameTests
{
    [Fact]
    public async Task AStackedFourthSeatGeyserReplaysTheSameMana()
    {
        const int seed = 349152073;
        static GameFacade Position()
        {
            var land = new Seat(Battlefield: ["Mountain"]);
            var table = LiveTable.Create(land, land, land,
                new Seat(Hand: [Geyser], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]));
            foreach (var opponent in table.Facade.Seats.Take(3))
                ((Permanent)opponent.Zones.Battlefield.CardsView.Single()).Tap();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watchingLive = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var caster = live.Seats[3];
        var card = Assert.Single(caster.Zones.Hand.CardsView, candidate => candidate.Name == Geyser);
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not Spell)
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([])
                : prompt.PlayerId == caster.Id && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? LiveTable.Cast(card)
                    : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, answer);
        }

        var original = Assert.IsType<Spell>(live.LiveStack.Top);
        var source = original.SourceObject!.Value;
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, prompt, source);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        var replayed = Assert.IsType<Spell>(replay.LiveStack.Top);
        Assert.Equal((original.Id, original.SourceObject), (replayed.Id, replayed.SourceObject));
        Assert.Same(replay.Seats[3], replayed.Controller);
        Assert.Equal(expected, await Resolve(replay, repeated, restored, source));
    }

    [Fact]
    public async Task AReplayedCopyAndItsForkKeepTheCopiedSpellsManaProvenance()
    {
        const int seed = 789053375;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Geyser], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(Hand: ["Reverberate", "Lightning Bolt"], Battlefield: ["Fellwar Stone", "Fellwar Stone"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(next => prompts.Writer.TryWrite(next));
        var geyser = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == Geyser);
        var reverberate = Assert.Single(live.Bob.Zones.Hand.CardsView, card => card.Name == "Reverberate");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not Spell { IsCopy: true })
        {
            GameCommand command = CanCast(offer, geyser) ? LiveTable.Cast(geyser)
                : CanCast(offer, reverberate) ? LiveTable.Cast(reverberate)
                : offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([Assert.Single(offer.StackCandidates!).Id])
                    : NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var original = Assert.Single(live.LiveStack.GetAll().OfType<Spell>(), spell => !spell.IsCopy);
        var originalSource = original.SourceObject!.Value;
        var copy = Assert.IsType<Spell>(live.LiveStack.Top);
        Assert.Same(live.Bob, copy.Controller);
        var expectedSource = ManaUnit.SourceOf(copy);
        Assert.Equal(copy.Id, expectedSource.CardId);
        Assert.NotEqual(originalSource, expectedSource);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        var replayCopy = Assert.IsType<Spell>(replay.LiveStack.Top);
        Assert.True(replayCopy.IsCopy);
        Assert.Equal(copy.Id, replayCopy.Id);
        Assert.Same(replay.Bob, replayCopy.Controller);

        var fork = SandboxGame.From(replay.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            replay.LiveStack, replay.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Empty(fork.Game.Players[0].ManaPool.Units);
        AssertMana(fork.Game.Players[1], expectedSource, 5);
        Assert.Empty(replay.Bob.ManaPool.Units);

        var liveSpent = await SpendCopiedMana(live, prompts, offer, expectedSource, originalSource);
        var replaySpent = await SpendCopiedMana(replay, replayPrompts, restored, expectedSource, originalSource);
        Assert.Equal(liveSpent, replaySpent);
    }

    private static async Task<SpentMana> SpendCopiedMana(GameFacade game, Channel<PromptDto> prompts, PromptDto offer,
        ObjectRef copySource, ObjectRef originalSource)
    {
        while (game.LiveStack.Count > 0)
            offer = await Answer(game, prompts, offer, NextCommand(game, offer));
        Assert.Empty(game.Alice.ManaPool.Units);
        AssertMana(game.Bob, copySource, 5);

        var bolt = Assert.Single(game.Bob.Zones.Hand.CardsView, card => card.Name == "Lightning Bolt");
        while (!CanCast(offer, bolt))
            offer = await Answer(game, prompts, offer, NextCommand(game, offer));
        offer = await Answer(game, prompts, offer, LiveTable.Cast(bolt));
        while (game.LiveStack.Top is not Spell)
        {
            var command = offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([game.Alice.Id])
                : NextCommand(game, offer);
            offer = await Answer(game, prompts, offer, command);
        }

        var spent = Assert.IsType<Spell>(game.LiveStack.Top).ManaSpent;
        Assert.Equal(0, spent.From(originalSource));
        Assert.Equal(new SpentMana(ManaColor.Red, copySource, Snow: false), Assert.Single(spent.Units));
        AssertMana(game.Bob, copySource, 4);
        return Assert.Single(spent.Units);
    }

    private static bool CanCast(PromptDto offer, ICard card) =>
        offer.PlayerId == card.Owner!.Id && offer.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true;

    private static GameCommand NextCommand(GameFacade game, PromptDto offer) =>
        offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, offer);

    private static async Task<ManaUnit[]> Resolve(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        ObjectRef source)
    {
        while (facade.LiveStack.Count != 0)
            prompt = await Answer(facade, prompts, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        var caster = facade.Seats[3];
        AssertMana(caster, source, 3);
        var units = caster.ManaPool.Units.ToArray();
        var step = facade.CurrentPhase;
        while (facade.CurrentPhase == step)
            prompt = await Answer(facade, prompts, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        Assert.Empty(caster.ManaPool.Units);
        return units;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand answer)
    {
        await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
