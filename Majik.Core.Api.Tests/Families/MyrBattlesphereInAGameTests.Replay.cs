using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MyrBattlesphereInAGameTests
{
    private const int Seed = 349015819;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClientPickerAndTwoRestoresKeepTheWholeRange(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var original = await ToPicker(live, prompts);

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(live, forkPrompts);
        var forkChoice = await Current(forkPrompts);
        var childPrompts = Channel.CreateUnbounded<PromptDto>();
        using var child = await Restore(fork, childPrompts);
        var childChoice = await Current(childPrompts);
        Assert.Equal(original.ChoiceView, childChoice.ChoiceView);
        var chosen = OnBoard(live, "Gold Myr").InstanceId;

        var paid = await Answer(child, childPrompts, childChoice, new ChoiceCommand(childChoice.ChoiceView!.Kind, [chosen]));
        Assert.Equal(19, child.Bob.LifeTotal);
        Assert.True(OnBoard(child, "Gold Myr").IsTapped);
        Assert.Equal(5, OnBoard(child, Name).GetEffectivePower());
        Assert.False(OnBoard(live, "Gold Myr").IsTapped);
        Assert.False(OnBoard(fork, "Gold Myr").IsTapped);
        Assert.Contains(nameof(PassPriorityCommand), paid.ExpectedKinds);

        await Answer(fork, forkPrompts, forkChoice, new CancelCastCommand());
        Assert.Equal(20, fork.Bob.LifeTotal);
        Assert.False(OnBoard(fork, "Gold Myr").IsTapped);
        await Answer(live, prompts, original, new ChoiceCommand(original.ChoiceView!.Kind, [chosen]));
        Assert.Equal(Fingerprint(child), Fingerprint(live));

        Task<GameFacade> Restore(GameFacade game, Channel<PromptDto> channel)
        {
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
            return GameFacade.FromSnapshot(snapshot, () => Position(seats),
                replay => replay.SubscribePrompts(p => channel.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }
    }

    [Fact]
    public async Task TheClientCanSubmitAnEmptyTapSelection()
    {
        using var game = Position(2, "Gold Myr");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var picker = await ToPicker(game, prompts, maximum: 1);

        await Answer(game, prompts, picker, new ChoiceCommand(picker.ChoiceView!.Kind, []));

        Assert.False(OnBoard(game, "Gold Myr").IsTapped);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(4, OnBoard(game, Name).GetEffectivePower());
    }

    [Fact]
    public async Task ThePayerCanConcedeAtTheTapChoice()
    {
        using var game = Position(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await ToPicker(game, prompts);
        var myr = OnBoard(game, "Gold Myr");

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);

        Assert.True(game.Alice.HasLost);
        Assert.False(myr.IsTapped);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.True(game.LiveStack.IsEmpty);
    }

    private static GameFacade Position(int seats, params string[] myr)
    {
        if (myr.Length == 0) myr = ["Gold Myr", "Silver Myr"];
        var payer = new Seat(Battlefield: [Name, .. myr]);
        return (seats == 2 ? LiveTable.Create(payer, new Seat())
            : LiveTable.Create(payer, new Seat(), new Seat(), new Seat())).Facade;
    }

    private static Permanent OnBoard(GameFacade game, string name) =>
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> ToPicker(GameFacade game, Channel<PromptDto> prompts, int maximum = 2)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var next = await Next(prompts);
        while (next.ChoiceView is null)
        {
            Assert.NotEqual(StepStateType.DeclareBlockers, game.CurrentPhase);
            Assert.Null(next.YesNoView);
            var command = next.AttackOptions is not null
                ? new DeclareAttackersCommand([new(OnBoard(game, Name).InstanceId, game.Bob.Id)])
                : SnapshotReplayTests.NextCommand(game, next);
            next = await Answer(game, prompts, next, command);
        }
        Assert.Equal(game.Alice.Id, next.PlayerId);
        Assert.Contains("Choose what to tap", next.Label ?? "");
        Assert.Equal((0, maximum), (next.ChoiceView.Min, next.ChoiceView.Max));
        Assert.Equal(maximum, next.Candidates!.Count);
        Assert.Contains(nameof(CancelCastCommand), next.ExpectedKinds);
        return next;
    }

    private static async Task<PromptDto> Current(Channel<PromptDto> prompts)
    {
        var current = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) current = newer;
        return current;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto current, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
