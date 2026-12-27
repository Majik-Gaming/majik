using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BorrowedQuotedTriggerInAGameTests
{
    private const int Seed = 352461197;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAnnouncedEntryAndHitReplayToTheSamePromptAndBoard(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats);
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Grilka);
        var results = new Dictionary<string, (GameSnapshot Save, string State, Guid Player, string[] Kinds)>();
        table.Observe = prompt =>
        {
            if (live.LiveStack.Top is not TriggeredAbility { Program: TriggerProgram.FrameProgram frame }
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            var name = frame.Frame.When.GetType().Name;
            if (results.ContainsKey(name)) return;
            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            results.Add(name, (snapshot, Fingerprint(live), prompt.PlayerId, prompt.ExpectedKinds.ToArray()));
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)), maxTurns: 1);

        Assert.Empty(table.Problems);
        AssertTreasures(live.Alice, 3);
        Assert.Equal(2, results.Count);
        foreach (var (name, (save, expected, player, kinds)) in results)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(save, () => Position(seats).Facade,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(prompts);
            while (prompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(player, restored.PlayerId);
            Assert.Equal(kinds, restored.ExpectedKinds);
            Assert.Equal(expected, Fingerprint(replay));
            Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            while (!replay.LiveStack.IsEmpty)
                restored = await Submit(replay, prompts, restored, new PassPriorityCommand());

            if (name == nameof(TriggerDef.EntersSelf))
            {
                var borrowed = replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Hill Giant");
                AssertBorrowed(borrowed, replay.Alice);
            }
            else
            {
                AssertTreasures(replay.Alice, 3);
                Assert.Equal(live.Bob.LifeTotal, replay.Bob.LifeTotal);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnUnansweredTargetCanBeReplayedWithAnotherChoice(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position(seats, alternative: true);
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Grilka);
        GameSnapshot? choosing = null;
        table.Observe = prompt =>
        {
            if (prompt.TargetsView is not null)
            {
                Assert.Equal(2, prompt.Candidates!.Count);
                choosing ??= JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            }
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)), maxTurns: 1);
        Assert.Empty(table.Problems);
        AssertTreasures(table.Alice, 3);
        Assert.NotNull(choosing);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(choosing, () => Position(seats, alternative: true).Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var offered = await Next(prompts);
        while (prompts.Reader.TryRead(out var later)) offered = later;
        Assert.NotNull(offered.TargetsView);
        if (seats == 4)
        {
            await replay.ConcedeAsync(replay.Bob.Id).WaitAsync(HangGuard.Bound);
            offered = await Next(prompts);
            Assert.Equal("Ornithopter", Assert.Single(offered.Candidates!).Name);
        }
        var changed = offered.Candidates!.Single(card => card.Name == "Ornithopter");
        offered = await Submit(replay, prompts, offered, new ChooseTargetsCommand([changed.InstanceId]));
        while (!replay.LiveStack.IsEmpty)
            offered = await Submit(replay, prompts, offered, new PassPriorityCommand());

        var borrowed = replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Ornithopter");
        AssertBorrowed(borrowed, replay.Alice);
        AssertTreasures(table.Alice, 3);
        Assert.DoesNotContain(table.Alice.Zones.Battlefield.CardsView, card => card.Name == "Ornithopter");
    }

    private static LiveTable Position(int seats, bool alternative = false)
    {
        var alice = new Seat(Hand: [Grilka],
            Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]);
        var bob = new Seat(Battlefield: alternative && seats == 2 ? ["Hill Giant", "Ornithopter"] : ["Hill Giant"]);
        var carol = new Seat(Battlefield: alternative ? ["Ornithopter"] : []);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, carol, new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        var host = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(host.InstanceId);
        table.AttackAnswer = prompt => host.Controller == table.Alice && prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new AttackerDeclarationDto(host.InstanceId, table.Bob.Id)])
            : new DeclareAttackersCommand([]);
        return table;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
}
