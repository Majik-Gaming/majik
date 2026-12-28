using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryHasteInAGameTests
{
    private const int ReplaySeed = 352984521;
    private const string ReplayCreature = "Grizzly Bears";
    private const string ReplayLand = "Forest";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingThePrivateChoiceCanTakeOrDeclineWithoutChangingTheParent(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var table = ReplayTable(seats);
        using var live = table.Facade;
        var liveMoves = HandArrivals(live);
        GameSnapshot? snapshot = null;
        PromptDto? original = null;
        ObjectRef? committed = null;
        string? pending = null, resolved = null;
        table.ChoiceAnswer = prompt => IsHasteChoice(prompt) ? AnswerHaste(prompt, take: true) : null;
        table.Observe = prompt =>
        {
            if (IsHasteChoice(prompt))
            {
                original = prompt;
                Assert.Equal(table.Alice.Id, prompt.PlayerId);
                Assert.Equal(ReplayCreature, Assert.Single(prompt.ChoiceOptions!).Label);
                pending = Fingerprint(live);
                snapshot = live.SaveSnapshot();
            }
            else if (snapshot is not null && resolved is null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                resolved = Fingerprint(live);
                committed = ((Card)table.In(table.Alice, ZoneType.Battlefield, ReplayCreature)).Ref;
            }
        };
        await table.RunAsync(table.InMain(() => PlayReplayLand(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(original);
        Assert.NotNull(snapshot);
        Assert.NotNull(resolved);
        Assert.NotNull(committed);
        var parent = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        foreach (var take in new[] { true, false })
        {
            using var branchIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            List<ObjectRef> replayMoves = [];
            using var replay = await GameFacade.FromSnapshot(saved, () => ReplayTable(seats).Facade, facade =>
            {
                replayMoves = HandArrivals(facade);
                facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            }).WaitAsync(HangGuard.Bound);
            Assert.Equal(pending, Fingerprint(replay));
            var question = await Next();
            Assert.Equal(original.Label, question.Label);
            Assert.Equal(original.ChoiceOptions!.Select(option => (option.Id, option.Label)),
                question.ChoiceOptions!.Select(option => (option.Id, option.Label)));

            await replay.SubmitAsync(AnswerHaste(question, take) with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next()).ExpectedKinds);
            Assert.Equal(take, resolved == Fingerprint(replay));
            Assert.Equal(parent, Fingerprint(live));
            var zone = take ? ZoneType.Battlefield : ZoneType.Hand;
            var card = Assert.IsAssignableFrom<Permanent>(Assert.Single(replay.Alice.Zones.GetZone(zone).CardsView, c => c.Name == ReplayCreature));
            Assert.Equal(take, card.HasEffectiveKeyword("Haste"));
            Assert.Equal(take, card.Ref == committed);
            Assert.Equal(take ? liveMoves : liveMoves.Take(1), replayMoves);

            async Task<PromptDto> Next()
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                while (prompts.Reader.TryRead(out var later)) prompt = later;
                return prompt;
            }
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ConcedingBeforeOrDuringTheChoiceCannotCommitAnEntrant(int seats, bool during)
    {
        var table = ReplayTable(seats);
        using var live = table.Facade;
        var chosen = table.In(table.Alice, ZoneType.Hand, ReplayCreature);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(retired, prompt);
        table.Observe = prompt =>
        {
            if (concession is not null || prompt.PlayerId != live.Alice.Id) return;
            if (during ? !IsHasteChoice(prompt) : live.LiveStack.Top is not Majik.Core.Abilities.TriggeredAbility) return;
            retired = prompt;
            concession = live.ConcedeAsync(live.Alice.Id);
        };

        await table.RunAsync(table.InMain(() => PlayReplayLand(table)));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(live.Alice.HasLost);
        Assert.False(chosen.IsPresentOnBattlefield);
    }

    private static LiveTable ReplayTable(int seats)
    {
        var mine = new Seat(Hand: [ReplayCreature, ReplayLand]);
        var other = new Seat();
        var table = seats == 2 ? LiveTable.Create(mine, other) : LiveTable.Create(mine, other, other, other);
        table.Seed = ReplaySeed;
        table.KeepOpeningHands = true;
        var text = Watch + SliceInfo.Lower(Entry) + Haste + ".";
        var row = new CardEntity { Name = "Haste Replay Fixture", TypeLine = "Enchantment", OracleText = text };
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(row, text));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
        var source = DefinitionBuild.Build(CardDefinition.Enchantment(row.Name, "{1}").WithAbility(frame).Build(), table.Alice);
        StartingPosition.Put(table.Facade, table.Alice, source, ZoneType.Battlefield);
        return table;
    }

    private static PlayLandCommand PlayReplayLand(LiveTable table) =>
        new(table.In(table.Alice, ZoneType.Hand, ReplayLand).InstanceId);

    private static bool IsHasteChoice(PromptDto prompt) =>
        prompt.ChoiceView is not null && prompt.Label?.Contains("That creature gains haste", StringComparison.Ordinal) == true;

    private static ChoiceCommand AnswerHaste(PromptDto prompt, bool take) =>
        new(prompt.ChoiceView!.Kind, take ? [Assert.Single(prompt.ChoiceOptions!).Id] : []);

    private static List<ObjectRef> HandArrivals(GameFacade game)
    {
        var moves = new List<ObjectRef>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Hand, ToZone: ZoneType.Battlefield, ArrivedCard: Card card })
                moves.Add(card.Ref);
        });
        return moves;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
