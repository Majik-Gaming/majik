using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDealerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayWithAnExactDealerOnTheStack(int seats)
    {
        const int seed = 104;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Card);
        var dealer = Assert.IsAssignableFrom<Permanent>(table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears"));
        table.BobAttacks.Add((dealer.InstanceId, () => table.Alice.Id));
        GameSnapshot? stacked = null;
        string? fingerprint = null;
        Guid? firingId = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (live.LiveStack.Top is RepeatingDelayedTriggeredAbility firing && stacked is null)
            {
                Assert.Equal(dealer.Ref, firing.TriggeringObject?.Object);
                stacked = live.SaveSnapshot();
                fingerprint = Fingerprint(live);
                firingId = firing.Id;
            }
        };
        await table.RunAsync(prompt => live.CurrentPhase == StepStateType.DeclareAttackers
            && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell) : null,
            firstPlayerSlot: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.NotNull(stacked);
        Assert.Equal(ZoneType.Graveyard, dealer.Zone);
        Tokens(table.Alice, 1);
        using var restored = await Replay(stacked);
        Assert.Equal(fingerprint, Fingerprint(restored));
        var exact = Assert.IsType<RepeatingDelayedTriggeredAbility>(restored.LiveStack.Top);
        Assert.Equal(firingId, exact.Id);
        Assert.Equal(dealer.InstanceId, exact.TriggeringObject?.Card.InstanceId);
        using var finished = await Replay(live.SaveSnapshot());
        Assert.Equal(Fingerprint(live), Fingerprint(finished));

        LiveTable Position()
        {
            var defender = new Seat(Hand: [Card], Battlefield: ["Plains", "Plains", "Plains", "Plains"]);
            var attacker = new Seat(Battlefield: ["Grizzly Bears"]);
            var position = seats == 2 ? LiveTable.Create(defender, attacker)
                : LiveTable.Create(defender, attacker, new Seat(), new Seat());
            position.KeepOpeningHands = true;
            position.Seed = seed;
            return position;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var json = JsonSerializer.Serialize(snapshot);
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(json)!, () => Position().Facade)
                .WaitAsync(HangGuard.Bound);
        }

        static string Fingerprint(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack,
            facade.Triggers.PendingCount, includeStackIdentity: true);
    }
}
