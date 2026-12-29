using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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

public sealed class LandDecisionReplayInAGameTests
{
    private const int Seed = 451818;
    private const string Bounce = "Azorius Chancery";
    private const string Shock = "Hallowed Fountain";
    private const string Fetch = "Flooded Strand";

    [Theory]
    [InlineData("search")]
    [InlineData("payment")]
    [InlineData("return")]
    [InlineData("return-only")]
    public async Task SaveAndIndependentReplayResumeTheSameLandDecision(string question)
    {
        var bounce = question is "return" or "return-only";
        var onlyLand = question == "return-only";
        GameFacade Position() => MakeTable(bounce, onlyLand);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var stream = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => stream.Writer.TryWrite(prompt));
        var source = (bounce ? live.Alice.Zones.Hand : live.Alice.Zones.Battlefield).GetCards()
            .Single(card => card.Name == (bounce ? Bounce : Fetch));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(stream);
        while (!IsQuestion(prompt, question))
        {
            GameCommand command = SnapshotCommand(source, prompt, bounce) ?? SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, stream, prompt, command);
        }

        prompt.PlayerId.Should().Be(live.Alice.Id);
        if (bounce)
        {
            string[] legal = onlyLand ? [Bounce] : [Bounce, "Island"];
            prompt.Candidates!.Select(c => c.Name).Should().BeEquivalentTo(legal);
            prompt.Label.Should().Be("choose from battlefield");
            prompt.ChoiceView!.Min.Should().Be(1);
        }
        else if (question == "search")
        {
            prompt.SearchedLibraryOf.Should().Be(live.Alice.Id);
            prompt.Candidates!.Should().OnlyContain(c => c.Name == Shock);
        }
        else prompt.YesNoView!.SourceCardName.Should().Be(Shock);

        var savedText = JsonSerializer.Serialize(live.SaveSnapshot());
        var saved = JsonSerializer.Deserialize<GameSnapshot>(savedText)!;
        var position = Fingerprint(live);
        var replayStream = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await Restore(saved, Position, replayStream);
        var restored = await Latest(replayStream);
        CheckQuestion(restored, prompt);
        Fingerprint(replay).Should().Be(position);
        var replayed = await Finish(replay, replayStream, restored, bounce);
        Fingerprint(live).Should().Be(position, "answering a copied game does not move the parent's cards or spend its life");
        replayed.Should().Be(await Finish(live, stream, prompt, bounce));
    }

    private static GameFacade MakeTable(bool bounce, bool onlyLand) => LiveTable.Create(
        bounce ? new Seat(Hand: [Bounce], Battlefield: onlyLand ? [] : ["Island"])
            : new Seat(Battlefield: [Fetch], Library: [.. Enumerable.Repeat(Shock, 12)], Wastes: 12),
        new Seat(), new Seat(), new Seat()).Facade;

    private static GameCommand? SnapshotCommand(ICard source, PromptDto prompt, bool bounce)
    {
        if (bounce && prompt.LegalActions?.PlayableLandIds.Contains(source.InstanceId) == true)
            return new PlayLandCommand(source.InstanceId);
        var offers = prompt.LegalActions?.ActivatableAbilities;
        var fetch = offers?.SingleOrDefault(offer => offer.PermanentInstanceId == source.InstanceId);
        if (!bounce && fetch is not null) return new ActivateAbilityCommand(source.InstanceId, fetch.AbilityId);
        return prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand))
            ? new ChooseLibraryPickCommand(prompt.Candidates!.First().InstanceId)
            : null;
    }

    private static bool IsQuestion(PromptDto prompt, string question) => question switch
    {
        "search" => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)),
        "payment" => prompt.YesNoView?.SourceCardName == Shock,
        _ => prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.Candidates?.Any(card => card.Name == Bounce) == true,
    };

    private static void CheckQuestion(PromptDto actual, PromptDto expected)
    {
        actual.PlayerId.Should().Be(expected.PlayerId);
        actual.ExpectedKinds.Should().Equal(expected.ExpectedKinds);
        actual.Label.Should().Be(expected.Label);
        actual.YesNoView.Should().BeEquivalentTo(expected.YesNoView);
        (actual.Candidates ?? []).Select(c => c.Name).Should().Equal((expected.Candidates ?? []).Select(c => c.Name));
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> stream, PromptDto prompt, bool bounce)
    {
        if (bounce)
        {
            var returned = prompt.Candidates!.FirstOrDefault(card => card.Name == "Island") ?? prompt.Candidates!.Single();
            await Answer(game, stream, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [returned.InstanceId]));
            game.Alice.Zones.Hand.CardsView.Should().Contain(card => card.Name == returned.Name);
        }
        else
        {
            if (IsQuestion(prompt, "search"))
                prompt = await Answer(game, stream, prompt, new ChooseLibraryPickCommand(prompt.Candidates!.First().InstanceId));
            game.Alice.LifeTotal.Should().Be(19);
            await Answer(game, stream, prompt, new ChooseYesNoCommand(true));
            game.Alice.LifeTotal.Should().Be(17);
            game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should()
                .ContainSingle(card => card.Name == Shock).Which.IsTapped.Should().BeFalse();
        }
        return Fingerprint(game);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

    private static Task<GameFacade> Restore(GameSnapshot saved, Func<GameFacade> build, Channel<PromptDto> stream) =>
        GameFacade.FromSnapshot(saved, build, game => game.SubscribePrompts(p => stream.Writer.TryWrite(p)))
            .WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(Channel<PromptDto> stream) =>
        stream.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Latest(Channel<PromptDto> stream)
    {
        var prompt = await Next(stream);
        while (stream.Reader.TryRead(out var later)) prompt = later;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> stream, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(stream);
    }
}
