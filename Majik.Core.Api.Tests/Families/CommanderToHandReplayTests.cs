using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderToHandReplayTests
{
    private const int Seed = 359237572;
    private const string Beacon = "Command Beacon";
    private const string Commander = "Kari Zev, Skyship Raider";

    [Fact]
    public async Task AChoiceSaveReplaysThePublicMoveAndCanTakeTheReplacementInstead()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var commander = Assert.IsAssignableFrom<Card>(Assert.Single(live.Alice.Zones.Command.CardsView));
        var source = table.In(live.Alice, ZoneType.Battlefield, Beacon);
        GameSnapshot? saved = null;
        string? resolved = null;
        List<ObjectRef> liveMoves = [];
        ObserveMove(live, liveMoves);
        table.YesNoAnswer = false;
        table.Observe = prompt =>
        {
            if (IsChoice(prompt))
            {
                Assert.Equal(1, prompt.ChoiceView!.Min);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && commander.Zone == ZoneType.Hand) resolved ??= Fingerprint(live);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, CommanderToHandInAGameTests.Transfer(source).Id)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);
        Assert.Single(liveMoves);
        var known = live.GetStateFor(live.Bob.Id)!.Players.Single(seat => seat.Id == live.Alice.Id).Hand.Cards;
        Assert.True(Assert.Single(known, card => card.InstanceId == commander.InstanceId).IsRevealed);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        foreach (var replace in new[] { false, true })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            List<ObjectRef> replayMoves = [];
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade, facade =>
            {
                ObserveMove(facade, replayMoves);
                facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            }).WaitAsync(HangGuard.Bound);
            var choice = await Next();
            Assert.True(IsChoice(choice));
            var option = Assert.Single(choice.ChoiceOptions!);
            await replay.SubmitAsync(new ChoiceCommand(choice.ChoiceView!.Kind, [option.Id]) { PlayerId = choice.PlayerId })
                .WaitAsync(HangGuard.Bound);
            var replacement = await Next();
            Assert.Contains("instead of your hand", replacement.YesNoView?.Question, StringComparison.Ordinal);
            GameCommand reply = replacement.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))
                ? new ChooseYesNoCommand(replace)
                : new ChoiceCommand(replacement.ChoiceView!.Kind, [], YesNo: replace);
            await replay.SubmitAsync(reply with { PlayerId = replacement.PlayerId }).WaitAsync(HangGuard.Bound);
            await Next();
            if (replace)
            {
                Assert.Empty(replayMoves);
                Assert.Equal(option.Id, Assert.Single(replay.Alice.Zones.Command.CardsView).InstanceId);
            }
            else
            {
                Assert.Equal(liveMoves, replayMoves);
                Assert.Equal(resolved, Fingerprint(replay));
            }

            async Task<PromptDto> Next()
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) prompt = later;
                return prompt;
            }
        }
    }

    [Fact]
    public async Task ALaterDrawWithTheCommandersNameStaysHiddenInTheSavedAndReplayedGame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(sameNamedDraws: true);
        using var live = table.Facade;
        var commander = Assert.Single(live.Alice.Zones.Command.CardsView);
        var source = table.In(live.Alice, ZoneType.Battlefield, Beacon);
        ICard? laterDraw = null;
        GameSnapshot? saved = null;
        table.YesNoAnswer = false;
        live.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == live.Alice && commander.Zone == ZoneType.Hand)
                laterDraw ??= draw.Card;
        });
        table.Observe = _ =>
        {
            if (laterDraw is not null)
                saved ??= live.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId,
            CommanderToHandInAGameTests.Transfer(source).Id)), maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.NotNull(laterDraw);
        Assert.NotNull(saved);
        AssertHandVisibility(live, laterDraw.InstanceId);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(sameNamedDraws: true).Facade)
            .WaitAsync(HangGuard.Bound);
        AssertHandVisibility(replay, laterDraw.InstanceId);

        void AssertHandVisibility(GameFacade facade, Guid laterDrawId)
        {
            var owner = facade.GetStateFor(facade.Alice.Id)!.Players.Single(seat => seat.Id == facade.Alice.Id).Hand.Cards;
            var opponent = facade.GetStateFor(facade.Bob.Id)!.Players.Single(seat => seat.Id == facade.Alice.Id).Hand.Cards;
            var index = owner.Select(card => card.InstanceId).ToList().IndexOf(laterDrawId);
            Assert.InRange(index, 0, owner.Count - 1);
            Assert.Equal(Commander, owner[index].Name);
            Assert.False(owner[index].IsRevealed);
            Assert.Equal("(hidden)", opponent[index].Name);
            var visible = Assert.Single(opponent, card => card.IsRevealed);
            Assert.Equal(commander.InstanceId, visible.InstanceId);
            Assert.Equal(Commander, visible.Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheControllerCanConcedeBeforeOrDuringTheChoice(bool during)
    {
        var table = Position();
        using var facade = table.Facade;
        var source = table.In(facade.Alice, ZoneType.Battlefield, Beacon);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(retired, prompt);
        table.Observe = prompt =>
        {
            if (concession is not null || (during ? !IsChoice(prompt) : facade.LiveStack.Top is not StackActivation)) return;
            retired = prompt;
            concession = facade.ConcedeAsync(facade.Alice.Id);
        };
        List<ObjectRef> moves = [];
        ObserveMove(facade, moves);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, CommanderToHandInAGameTests.Transfer(source).Id)), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(facade.Alice.HasLost);
        Assert.Empty(moves);
    }

    private static LiveTable Position(bool sameNamedDraws = false)
    {
        var alice = sameNamedDraws
            ? new Seat(Battlefield: [Beacon], Library: Enumerable.Repeat(Commander, 12).ToArray(), Wastes: 0)
            : new Seat(Battlefield: [Beacon]);
        var table = LiveTable.CreateCommander(alice, Commander, new Seat(), "Isamaru, Hound of Konda");
        table.KeepOpeningHands = true;
        table.Seed = Seed;
        return table;
    }

    private static bool IsChoice(PromptDto prompt) =>
        prompt.Label?.Contains("commander to put into your hand", StringComparison.Ordinal) == true;

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static void ObserveMove(GameFacade facade, List<ObjectRef> moves) =>
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Command, ToZone: ZoneType.Hand, DepartingObject: { } before })
                moves.Add(before);
        });
}
