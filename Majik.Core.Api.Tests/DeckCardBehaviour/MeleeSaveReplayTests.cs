using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>#5694 — melee (CR 702.121a) in a saved game: replay rebuilds the combat's
/// declaration history, with the trigger on the stack and after it resolved.</summary>
public sealed class MeleeSaveReplayTests
{
    private const string Wings = "Wings of the Guard";
    private const string Bears = "Grizzly Bears";

    private static LiveTable Position() =>
        LiveTable.Create(new Seat(Battlefield: [Wings, Bears]), new Seat(), new Seat());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReplayedGameGivesTheSameMeleeBonus(bool triggerPending)
    {
        var table = Position();
        using var facade = table.Facade;
        var wings = (Creature)table.In(table.Alice, ZoneType.Battlefield, Wings);
        var bear = table.In(table.Alice, ZoneType.Battlefield, Bears);
        table.AttackAnswer = p => p.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand(
                [new(wings.InstanceId, table.Bob.Id), new(bear.InstanceId, table.Carol.Id)])
            : null;
        var step = triggerPending ? StepStateType.DeclareAttackers : StepStateType.DeclareBlockers;
        GameSnapshot? snapshot = null;
        var seen = (0, 0);
        table.Observe = p =>
        {
            if (p.PlayerId != table.Alice.Id || facade.CurrentPhase != step
                || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || table.StackCount != (triggerPending ? 1 : 0)) return;
            snapshot ??= facade.SaveSnapshot();
            seen = (wings.Power, wings.Toughness);
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(triggerPending ? (1, 1) : (3, 3), seen);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot!))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(
            saved.Log.Select(a => a.Command.GetType()),
            restored.SaveSnapshot().Log.Select(a => a.Command.GetType()));
        var rebuilt = restored.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == Wings);
        Assert.Equal(seen, (rebuilt.Power, rebuilt.Toughness));

        if (triggerPending)
        {
            Assert.Equal("Melee", Assert.IsType<TriggeredAbility>(Assert.Single(restored.LiveStack.GetAll())).KeywordName);
            await PassUntilResolved(restored);
            Assert.Equal((3, 3), (rebuilt.Power, rebuilt.Toughness));
        }
    }

    private static async Task PassUntilResolved(GameFacade game)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var seat = game.Seats.Single(s => game.RemoteAgentOf(s.Id).HasPending).Id;
        while (true)
        {
            await game.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (game.LiveStack.Count == 0) return;
            seat = next.PlayerId;
        }
    }
}
