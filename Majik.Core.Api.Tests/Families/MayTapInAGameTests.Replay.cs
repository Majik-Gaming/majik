using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MayTapInAGameTests
{
    private const int Seed = 349015819;
    private const string Raiders = "Redcap Raiders";
    private const string Goblin = "Goblin Piker";
    private const string Elf = "Llanowar Elves";

    private static GameFacade Position(int seats)
    {
        var payer = new Seat(Battlefield: [Raiders, Goblin, Elf, "Thraben Inspector"]);
        var rival = new Seat(Battlefield: ["Goblin Raider"]);
        return (seats == 2 ? LiveTable.Create(payer, rival)
            : LiveTable.Create(payer, rival, new Seat(), new Seat())).Facade;
    }

    private static Permanent OnBoard(GameFacade game, string name) =>
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.Name == name);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveForkAndReplayAtTheTapOffer(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var original = await ToOffer(live, prompts);

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(live, forkPrompts);
        var question = await Current(forkPrompts);
        Assert.Equal(original.YesNoView, question.YesNoView);

        var childPrompts = Channel.CreateUnbounded<PromptDto>();
        using var child = await Restore(fork, childPrompts);
        var childOffer = await Current(childPrompts);
        Assert.Equal(question.YesNoView, childOffer.YesNoView);
        var paid = await AnswerOffer(child, childPrompts, childOffer, true);

        Assert.False(OnBoard(live, Goblin).IsTapped);
        Assert.False(OnBoard(fork, Goblin).IsTapped);
        await AnswerOffer(fork, forkPrompts, question, false);
        Assert.Equal(paid, await AnswerOffer(live, prompts, original, true));
        Assert.False(OnBoard(fork, Goblin).IsTapped);

        Task<GameFacade> Restore(GameFacade source, Channel<PromptDto> channel)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(source.SaveSnapshot()))!;
            return GameFacade.FromSnapshot(saved, () => Position(seats),
                g => g.SubscribePrompts(p => channel.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PayerConcedesWithTheOfferOrChoiceOpen(bool accept)
    {
        using var game = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var offer = await ToOffer(game, prompts);
        var goblin = OnBoard(game, Goblin);
        var elf = OnBoard(game, Elf);
        if (accept) AssertTapChoice(game, await Submit(game, prompts, offer, new ChooseYesNoCommand(true)));

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);

        Assert.True(game.Alice.HasLost);
        Assert.False(goblin.IsTapped);
        Assert.False(elf.IsTapped);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            Assert.NotEqual(StepStateType.DeclareBlockers, game.CurrentPhase);
            var command = prompt.AttackOptions is not null
                ? new DeclareAttackersCommand([new(OnBoard(game, Raiders).InstanceId, game.Bob.Id)])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Submit(game, prompts, prompt, command);
        }
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Equal(Raiders, prompt.YesNoView.SourceCardName);
        Assert.Contains("tap an untapped non-Human creature you control", prompt.YesNoView.Question);
        return prompt;
    }

    private static ChoiceViewDto AssertTapChoice(GameFacade game, PromptDto prompt)
    {
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Contains(nameof(ChoiceCommand), prompt.ExpectedKinds);
        Assert.Contains("Choose what to tap", prompt.Label ?? "");
        var choice = Assert.IsType<ChoiceViewDto>(prompt.ChoiceView);
        Assert.Equal((1, 1), (choice.Min, choice.Max));
        Assert.Equal(new[] { OnBoard(game, Goblin).InstanceId, OnBoard(game, Elf).InstanceId }.Order(),
            prompt.Candidates!.Select(c => c.InstanceId).Order());
        return choice;
    }

    private static async Task<string> AnswerOffer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, bool pay)
    {
        var next = await Submit(game, prompts, offer, new ChooseYesNoCommand(pay));
        if (pay)
        {
            var choice = AssertTapChoice(game, next);
            Assert.False(OnBoard(game, Goblin).IsTapped);
            next = await Submit(game, prompts, next, new ChoiceCommand(choice.Kind, [OnBoard(game, Goblin).InstanceId]));
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(pay, OnBoard(game, Goblin).IsTapped);
        Assert.False(OnBoard(game, Elf).IsTapped);
        Assert.Equal(pay ? 4 : 3, OnBoard(game, Raiders).GetEffectivePower());
        Assert.True(game.LiveStack.IsEmpty);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var current = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) current = newer;
        return current;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
