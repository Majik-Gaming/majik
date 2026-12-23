using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Battle cry (CR 702.91a) in a saved game: replay rebuilds the combat with the trigger on the stack and
/// after it resolved, with the attackers split between two opponents of three.</summary>
public sealed class BattleCrySaveReplayTests
{
    private const string Partisan = "Loxodon Partisan";
    private const string Bears = "Grizzly Bears";

    private static LiveTable Position() =>
        LiveTable.Create(new Seat(Battlefield: [Partisan, Bears]), new Seat(), new Seat(), new Seat());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReplayedGameGivesTheSameBonus(bool triggerPending)
    {
        var table = Position();
        using var facade = table.Facade;
        var partisan = (Creature)table.In(table.Alice, ZoneType.Battlefield, Partisan);
        var bears = (Creature)table.In(table.Alice, ZoneType.Battlefield, Bears);
        table.AttackAnswer = p => p.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand(
                [new(partisan.InstanceId, table.Bob.Id), new(bears.InstanceId, table.Carol.Id)])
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
            seen = (partisan.Power, bears.Power);
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(triggerPending ? (3, 2) : (3, 3), seen);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot!))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var rebuilt = restored.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToDictionary(c => c.Name);
        Assert.Equal(seen, (rebuilt[Partisan].Power, rebuilt[Bears].Power));
        Assert.Equal(triggerPending ? ["Battle cry"] : [],
            restored.LiveStack.GetAll().Select(o => ((TriggeredAbility)o).KeywordName!));
    }
}
