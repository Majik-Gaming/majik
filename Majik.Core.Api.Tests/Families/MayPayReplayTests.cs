using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MayPayReplayTests
{
    private const int Seed = 7126;
    private const string Eye = "Mind's Eye";
    private const string Elf = "Llanowar Elves";

    private static GameFacade Position(int seats)
    {
        var payer = new Seat(Battlefield: [Eye, Elf]);
        return (seats == 2 ? LiveTable.Create(payer, new Seat())
            : LiveTable.Create(payer, new Seat(), new Seat(), new Seat())).Facade;
    }

    // Alice takes a turn without attacking. Bob's draw offers her the payment. Her only mana
    // ability is the Elf's (CR 302.6, 605.3a, 608.2g).
    private static async Task<PromptDto> ToOffer(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            Assert.False(game.ActivePlayerId == game.Seats[1].Id && game.CurrentPhase == StateMachine.StepStateType.PreCombatMain,
                "Bob's draw passed without an offer");
            var command = prompt.AttackOptions is not null ? new DeclareAttackersCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        Assert.Equal(game.Seats[0].Id, prompt.PlayerId);
        Assert.Equal(Eye, prompt.YesNoView.SourceCardName);
        Assert.Contains("{1}", prompt.YesNoView.Question);
        Assert.Contains("draw a card", prompt.YesNoView.Question);
        Assert.Null(prompt.YesNoView.AbilityKey);
        return prompt;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkAtTheQuestionAndReplayThePaymentFromACreature(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var original = await ToOffer(live, prompts);
        var hand = live.Seats[0].Zones.Hand.Count;

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(live, forkPrompts);
        var question = await Current(forkPrompts);
        Assert.Equal(original.YesNoView, question.YesNoView);
        Assert.Equal(fork.Seats[0].Id, question.PlayerId);

        var nestedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var nested = await Restore(fork, nestedPrompts);
        var again = await Current(nestedPrompts);
        Assert.Equal(question.YesNoView, again.YesNoView);
        var paid = await Resolve(nested, nestedPrompts, again, true);

        Assert.False(Creature(live).IsTapped);
        Assert.Equal(hand, live.Seats[0].Zones.Hand.Count);
        await Resolve(fork, forkPrompts, question, false);
        Assert.Equal(paid, await Resolve(live, prompts, original, true));
        Assert.False(Creature(fork).IsTapped);

        Task<GameFacade> Restore(GameFacade source, Channel<PromptDto> channel)
        {
            var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(source.SaveSnapshot()))!;
            return GameFacade.FromSnapshot(save, () => Position(seats),
                g => g.SubscribePrompts(p => channel.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }
    }

    // CR 800.4a: leaving while the offer or its mana chooser is open ends this resolution.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PayerLeavesBeforePaying(bool accepted)
    {
        using var game = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var offer = await ToOffer(game, prompts);
        if (accepted)
            Assert.Equal(Eye, (await Answer(game, prompts, offer, new ChooseYesNoCommand(true))).ManaPayment?.SourceName);
        var elf = Creature(game);
        await game.ConcedeAsync(game.Seats[0].Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);
        Assert.True(game.Seats[0].HasLost);
        Assert.False(elf.IsTapped);
        Assert.NotEqual(game.Seats[0].Id, next.PlayerId);
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static Permanent Creature(GameFacade game) =>
        Assert.Single(game.Seats[0].Zones.Battlefield.CardsView.OfType<Permanent>(), c => c.Name == Elf);

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, bool pay)
    {
        var before = game.Seats[0].Zones.Hand.Count;
        var elf = Creature(game);
        Assert.False(elf.IsTapped);
        var next = await Answer(game, prompts, offer, new ChooseYesNoCommand(pay));
        if (pay)
        {
            Assert.Equal(Eye, next.ManaPayment?.SourceName);
            Assert.Equal(game.Seats[0].Id, next.PlayerId);
            Assert.False(elf.IsTapped);
            next = await Answer(game, prompts, next, new ChooseManaCommand([elf.InstanceId]));
        }
        Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
        Assert.Equal(pay, elf.IsTapped);
        Assert.Equal(before + (pay ? 1 : 0), game.Seats[0].Zones.Hand.Count);
        Assert.True(game.LiveStack.IsEmpty);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> channel)
    {
        var current = await Next(channel);
        while (channel.Reader.TryRead(out var next)) current = next;
        return current;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
