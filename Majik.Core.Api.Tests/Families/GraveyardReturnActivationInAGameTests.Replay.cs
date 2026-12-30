using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardReturnActivationInAGameTests
{
    [Fact]
    public async Task TheOpponentsPendingGraveyardChoiceCanBeReplayedAndAnsweredIndependently()
    {
        const int seed = 3880;
        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Tasigur, the Golden Fang", "Island", "Island", "Island", "Island"],
                Graveyard: ["Opt", "Lightning Bolt", "Forest"]),
            new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var you = live.Alice;
        var chooser = live.Seats[^1];
        var source = (Permanent)you.Zones.Battlefield.GetCards().Single(card => card.Name == "Tasigur, the Golden Fang");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var opt = you.Zones.Graveyard.GetCards().Single(card => card.Name == "Opt");
        var bolt = you.Zones.Graveyard.GetCards().Single(card => card.Name == "Lightning Bolt");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var question = await Next(prompts);
        while (!(question.LegalActions?.ActivatableAbilities.Any(action => action.PermanentInstanceId == source.InstanceId) ?? false))
            question = await Answer(live, prompts, question, SnapshotReplayTests.NextCommand(live, question));
        question = await Answer(live, prompts, question, new ActivateAbilityCommand(source.InstanceId, ability.Id));
        while (question.ChoiceView is null)
            question = await Answer(live, prompts, question, question.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(live, question));
        Assert.Equal(you.Id, question.PlayerId);
        question = await Answer(live, prompts, question, new ChoiceCommand(question.ChoiceView.Kind, [chooser.Id]));
        Assert.Equal(chooser.Id, question.PlayerId);
        Assert.Equal((1, 1), (question.ChoiceView!.Min, question.ChoiceView.Max));
        question.Candidates!.Select(card => card.InstanceId).Should().BeEquivalentTo([opt.InstanceId, bolt.InstanceId]);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        async Task<string> Pick(GameFacade game, Channel<PromptDto> stream, PromptDto prompt, ICard chosen)
        {
            await Answer(game, stream, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [chosen.InstanceId]));
            Assert.Contains(game.Alice.Zones.Hand.GetCards(), card => card.InstanceId == chosen.InstanceId);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }

        async Task<string> Replay(ICard chosen)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var stream = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                game => game.SubscribePrompts(prompt => stream.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var resumed = await Next(stream);
            while (stream.Reader.TryRead(out var later)) resumed = later;
            Assert.Equal(question.PlayerId, resumed.PlayerId);
            Assert.Equal(question.ExpectedKinds, resumed.ExpectedKinds);
            Assert.Equal(question.Candidates!.Select(card => card.InstanceId), resumed.Candidates!.Select(card => card.InstanceId));
            return await Pick(replay, stream, resumed, chosen);
        }

        var expected = await Pick(live, prompts, question, opt);
        Assert.Equal(expected, await Replay(opt));
        Assert.NotEqual(expected, await Replay(bolt));
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
    }

    [Theory]
    [InlineData(Haven, Dragon, Ugin, false)]
    [InlineData(Haven, Dragon, Ugin, true)]
    [InlineData("Buried Ruin", "Mind Stone", "Ornithopter", false)]
    [InlineData("Buried Ruin", "Mind Stone", "Ornithopter", true)]
    public async Task ReplayKeepsTheOfferedAlternativesAndTheExactSelectedCard(string name, string pick, string alternate, bool afterPayment)
    {
        const int seed = 348578405;
        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [name, "Wastes", "Forest"], Graveyard: [pick, alternate, pick, "Nameless Inversion"]),
            new Seat(Graveyard: [alternate, pick])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var source = live.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == name);
        var options = live.Alice.Zones.Graveyard.GetCards().Where(card => card.Name == pick).ToArray();
        var other = live.Alice.Zones.Graveyard.GetCards().Single(card => card.Name == alternate);
        var chosen = options[^1].InstanceId;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var question = await Next(prompts);
        while (!(question.LegalActions?.ActivatableAbilities.Any(ability => ability.PermanentInstanceId == source.InstanceId) ?? false))
            question = await Answer(live, prompts, question, SnapshotReplayTests.NextCommand(live, question));
        question = await Answer(live, prompts, question, new ActivateAbilityCommand(source.InstanceId, ReturnAbility(source).Id));
        question.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
        question.Candidates!.Select(c => c.InstanceId).Should().BeEquivalentTo([options[0].InstanceId, chosen, other.InstanceId]);
        if (afterPayment) question = await Pay(live, prompts, question, chosen);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, question, chosen, source.InstanceId);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) resumed = later;

        resumed.PlayerId.Should().Be(question.PlayerId);
        resumed.ExpectedKinds.Should().Equal(question.ExpectedKinds);
        resumed.Candidates?.Select(c => c.InstanceId).Should().BeEquivalentTo(question.Candidates?.Select(c => c.InstanceId));
        (await Finish(replay, repeated, resumed, chosen, source.InstanceId)).Should().Be(expected);

        async Task<string> Finish(GameFacade game, Channel<PromptDto> stream, PromptDto prompt, Guid target, Guid land)
        {
            if (!afterPayment) prompt = await Pay(game, stream, prompt, target);
            game.LiveStack.Count.Should().Be(1);
            while (game.LiveStack.Count != 0)
                prompt = await Answer(game, stream, prompt, new PassPriorityCommand());
            game.Alice.Zones.Hand.GetCards().Where(card => card.Name == pick).Should().ContainSingle()
                .Which.InstanceId.Should().Be(target);
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(card => card.InstanceId == land);
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(card => card.InstanceId == options[0].InstanceId);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static async Task<PromptDto> Pay(GameFacade game, Channel<PromptDto> prompts, PromptDto question, Guid target)
    {
        var mana = await Answer(game, prompts, question, new ChooseTargetsCommand([target]));
        mana.ExpectedKinds.Should().Contain(nameof(ChooseManaCommand));
        return await Answer(game, prompts, mana, new ChooseManaCommand([]));
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto question, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
