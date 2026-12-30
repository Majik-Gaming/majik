using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SecondRemovalTargetInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JoinedSpellKeepsItsSeparateTargetsInTheFacadeAndReplay(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = JoinedTargetPosition(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var card = Find(live, "Leeching Bite", ZoneType.Hand);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed)).WaitAsync(HangGuard.Bound);
        var current = await Next(prompts);
        for (var step = 0; step < 40 && !current.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)); step++)
        {
            var cast = live.CurrentPhase == StepStateType.PreCombatMain && current.PlayerId == live.Alice.Id
                && current.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true;
            current = await Send(live, prompts, current, cast ? LiveTable.Cast(card) : SnapshotReplayTests.NextCommand(live, current));
        }

        Assert.Contains(nameof(ChooseTargetsCommand), current.ExpectedKinds);
        var first = Find(live, "Hill Giant").InstanceId;
        var second = Find(live, "Craw Wurm").InstanceId;
        Assert.Contains("target creature", current.Label, StringComparison.Ordinal);
        current = await Send(live, prompts, current, new ChooseTargetsCommand([first]));
        Assert.Contains("another target creature", current.Label, StringComparison.Ordinal);
        Assert.DoesNotContain(current.Candidates!, candidate => candidate.InstanceId == first);
        current = await Send(live, prompts, current, new ChooseTargetsCommand([second]));
        while (live.LiveStack.IsEmpty) current = await Send(live, prompts, current, new ChooseManaCommand([]));

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        await FinishJoinedSpell(live, prompts, current);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => JoinedTargetPosition(seats),
            game => game.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        await FinishJoinedSpell(replay, replayPrompts, await Next(replayPrompts));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static async Task FinishJoinedSpell(GameFacade facade, Channel<PromptDto> prompts, PromptDto current)
    {
        while (!facade.LiveStack.IsEmpty) current = await Send(facade, prompts, current, new PassPriorityCommand());
        Assert.Equal(4, Assert.IsAssignableFrom<Permanent>(Find(facade, "Hill Giant")).GetEffectivePower());
        Assert.Equal(5, Assert.IsAssignableFrom<Permanent>(Find(facade, "Craw Wurm")).GetEffectivePower());
    }

    private static GameFacade JoinedTargetPosition(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        string[][] initial = [["Leeching Bite", "Forest", "Forest", "Hill Giant"], ["Craw Wurm"], [], []];
        var setup = initial.Take(seats).Select((cards, index) => new SeatSetup($"Seat {index + 1}",
            cards.Concat(Enumerable.Repeat("Island", 16)).Select(name => DeckCardShellBuilder.Build(repo.GetByName(name)!))
                .ToList())).ToList();
        var facade = GameFacade.Create(new GameSetup(setup, repo, new GameOptions { UnprovedCardsArePlayable = true }));
        foreach (var player in facade.Seats)
            foreach (var card in player.Zones.Library.CardsView.Where(card => card.Name != "Island").ToArray())
                facade.Place(player, card, card.Name == "Leeching Bite" ? ZoneType.Hand : ZoneType.Battlefield);
        return facade;
    }
}
