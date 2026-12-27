using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MaySacrificeInAGameTests
{
    private const int Seed = 349015819;
    private const string Ogre = "Brawl-Bash Ogre";
    private const string Kor = "Kor, Cause of Vengeance";
    private const string Goblin = "Goblin Piker";
    private const string Elf = "Llanowar Elves";

    private static GameFacade Position(int seats, string source)
    {
        var payer = new Seat(Battlefield: [source, Goblin, Elf, "Mind Stone"]);
        var rival = new Seat(Battlefield: ["Goblin Raider"]);
        return (seats == 2 ? LiveTable.Create(payer, rival)
            : LiveTable.Create(payer, rival, new Seat(), new Seat())).Facade;
    }

    private static Permanent OnBoard(GameFacade game, string name) =>
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.Name == name);

    [Theory]
    [InlineData(2, Ogre)]
    [InlineData(2, Kor)]
    [InlineData(4, Ogre)]
    [InlineData(4, Kor)]
    public async Task SaveForkAndReplayAtTheSacrificeOffer(int seats, string source)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats, source);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var original = await ToOffer(live, prompts, source);

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(live, forkPrompts);
        var question = await Current(forkPrompts);
        Assert.Equal(original.YesNoView, question.YesNoView);

        var childPrompts = Channel.CreateUnbounded<PromptDto>();
        using var child = await Restore(fork, childPrompts);
        var childOffer = await Current(childPrompts);
        Assert.Equal(question.YesNoView, childOffer.YesNoView);
        var paid = await AnswerOffer(child, childPrompts, childOffer, true, source);

        Assert.Equal(ZoneType.Battlefield, OnBoard(live, Goblin).Zone);
        Assert.Equal(ZoneType.Battlefield, OnBoard(fork, Goblin).Zone);
        await AnswerOffer(fork, forkPrompts, question, false, source);
        Assert.Equal(paid, await AnswerOffer(live, prompts, original, true, source));
        Assert.Equal(ZoneType.Battlefield, OnBoard(fork, Goblin).Zone);

        Task<GameFacade> Restore(GameFacade parent, Channel<PromptDto> channel)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(parent.SaveSnapshot()))!;
            return GameFacade.FromSnapshot(saved, () => Position(seats, source),
                g => g.SubscribePrompts(p => channel.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }
    }

    [Theory]
    [InlineData(false, Ogre)]
    [InlineData(false, Kor)]
    [InlineData(true, Ogre)]
    [InlineData(true, Kor)]
    public async Task PayerConcedesWithTheOfferOrChoiceOpen(bool accept, string source)
    {
        using var game = Position(4, source);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var offer = await ToOffer(game, prompts, source);
        var goblin = OnBoard(game, Goblin);
        var elf = OnBoard(game, Elf);
        if (accept) AssertSacrificeChoice(game, await Submit(game, prompts, offer, new ChooseYesNoCommand(true)));

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);

        Assert.True(game.Alice.HasLost);
        Assert.DoesNotContain(game.Alice.Zones.Graveyard.CardsView, card => card == goblin || card == elf);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> prompts, string source)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            Assert.NotEqual(StepStateType.DeclareBlockers, game.CurrentPhase);
            var command = prompt.AttackOptions is not null
                ? new DeclareAttackersCommand([new(OnBoard(game, source).InstanceId, game.Bob.Id)])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Submit(game, prompts, prompt, command);
        }
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Equal(source, prompt.YesNoView.SourceCardName);
        Assert.Contains("sacrifice another creature", prompt.YesNoView.Question);
        return prompt;
    }

    private static ChoiceViewDto AssertSacrificeChoice(GameFacade game, PromptDto prompt)
    {
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Contains(nameof(ChoiceCommand), prompt.ExpectedKinds);
        Assert.Contains("to sacrifice", prompt.Label ?? "");
        var choice = Assert.IsType<ChoiceViewDto>(prompt.ChoiceView);
        Assert.Equal((1, 1), (choice.Min, choice.Max));
        Assert.Equal(new[] { OnBoard(game, Goblin).InstanceId, OnBoard(game, Elf).InstanceId }.Order(),
            prompt.Candidates!.Select(c => c.InstanceId).Order());
        return choice;
    }

    private static async Task<(string State, Guid? Sacrificed, Guid? Payer)> AnswerOffer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, bool pay, string source)
    {
        var hand = game.Alice.Zones.Hand.Count;
        var power = OnBoard(game, source).GetEffectivePower();
        var sacrifices = new List<PermanentSacrificedEvent>();
        game.EventBus.Subscribe<PermanentSacrificedEvent>(sacrifices.Add);
        var next = await Submit(game, prompts, offer, new ChooseYesNoCommand(pay));
        if (pay)
        {
            var choice = AssertSacrificeChoice(game, next);
            Assert.Equal(ZoneType.Battlefield, OnBoard(game, Goblin).Zone);
            next = await Submit(game, prompts, next, new ChoiceCommand(choice.Kind, [OnBoard(game, Goblin).InstanceId]));
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(pay, game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == Goblin));
        Assert.Equal(ZoneType.Battlefield, OnBoard(game, Elf).Zone);
        Assert.Equal(power + (pay ? 2 : 0), OnBoard(game, source).GetEffectivePower());
        Assert.Equal(hand + (pay && source == Kor ? 1 : 0), game.Alice.Zones.Hand.Count);
        Assert.True(game.LiveStack.IsEmpty);
        game.EventBus.Unsubscribe<PermanentSacrificedEvent>(sacrifices.Add);
        var sacrifice = pay ? Assert.Single(sacrifices) : null;
        if (!pay) Assert.Empty(sacrifices);
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true),
            sacrifice?.SacrificedCard.InstanceId, sacrifice?.SacrificingPlayer.Id);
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
