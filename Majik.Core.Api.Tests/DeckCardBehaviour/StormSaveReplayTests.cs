using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class StormSaveReplayTests
{
    [Fact]
    public async Task ReplayAtTheSecondCopyTargetKeepsTheFirstCopyAndBothDecisions()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Grapeshot"],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(), new Seat());

        var table = Position();
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var shot = table.In(table.Alice, ZoneType.Hand, "Grapeshot");
        var asked = 0;
        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        table.Observe = prompt =>
        {
            if (table.IsMain && facade.LiveStack.Top is TriggeredAbility { KeywordName: "Storm" })
                fork ??= Fork(facade.Game);
            if (prompt.Label?.Contains("(copy)", StringComparison.Ordinal) == true && asked == 1)
                saved ??= facade.SaveSnapshot();
        };
        table.TargetAnswer = prompt =>
        {
            if (prompt.Label?.Contains("(copy)", StringComparison.Ordinal) != true) return null;
            return new ChooseTargetsCommand(++asked == 1 ? [table.Carol.Id] : []);
        };

        GameCommand Bolt()
        {
            table.TargetOrder.Enqueue(table.Bob.Id);
            return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt"));
        }

        await table.RunAsync(table.InMain(Bolt, Bolt, () =>
        {
            table.TargetOrder.Enqueue(table.Bob.Id);
            return LiveTable.Cast(shot);
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(2, asked);
        Assert.NotNull(saved);
        Assert.Equal((12, 19), (table.Bob.LifeTotal, table.Carol.LifeTotal));

        Assert.NotNull(fork);
        var nested = Fork(fork.Game);
        foreach (var branch in new[] { fork, nested })
        {
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            Assert.Equal(11, branch.Game.Players[1].LifeTotal);
            Assert.Empty(branch.Game.Services.Stack.GetAll());
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        Assert.Equal((12, 19), await ResumeSnapshot(chooseNewTarget: false));
        Assert.Equal((13, 18), await ResumeSnapshot(chooseNewTarget: true));

        async Task<(int Bob, int Carol)> ResumeSnapshot(bool chooseNewTarget)
        {
            using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
            var carol = restored.Seats[2];
            var firstCopy = Assert.Single(restored.LiveStack.GetAll().OfType<Spell>(), spell => spell.IsCopy);
            Assert.Same(carol, Assert.Single(firstCopy.ChosenTargets));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = restored.SubscribePrompts(p => prompts.Writer.TryWrite(p));

            var seat = restored.Seats.Single(s => restored.RemoteAgentOf(s.Id).HasPending);
            var answer = new ChooseTargetsCommand(chooseNewTarget ? [carol.Id] : []) { PlayerId = seat.Id };
            await restored.SubmitAsync(answer).WaitAsync(HangGuard.Bound);
            while (true)
            {
                var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (restored.LiveStack.Count == 0 && restored.LiveStack.CurrentlyResolving is null) break;
                Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
                await restored.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            return (restored.Bob.LifeTotal, carol.LifeTotal);
        }
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = _ => [] },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
