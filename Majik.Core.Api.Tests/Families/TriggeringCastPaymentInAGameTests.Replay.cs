using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeringCastPaymentInAGameTests
{
    [Fact]
    public async Task SaveAndReplayRebuildThePaymentAfterTheCounteredSpellHasLeft()
    {
        const int seed = 63126;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        table.PreferTargets.Add(table.Bob.Id);
        GameSnapshot? pending = null;
        Guid firingId = default;
        var draws = 0;
        facade.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (pending is not null && e.Player == table.Alice) draws++;
        });

        await table.RunAsync(prompt =>
        {
            if (pending is null && shock.Zone == ZoneType.Graveyard && facade.LiveStack.Top is TriggeredAbility waiting)
            {
                firingId = waiting.Id;
                Assert.Equal(2, waiting.TriggeringCastManaSpent);
                pending = facade.SaveSnapshot();
            }
            return prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true ? LiveTable.Cast(shock) : null;
        }, prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(counter.InstanceId) != true || shock.Zone != ZoneType.Stack)
                return null;
            table.PreferTargets.Insert(0, facade.LiveStack.GetAll().OfType<Spell>().Single(s => s.Card == shock).Id);
            return LiveTable.Cast(counter);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(pending);
        Assert.Equal(2, draws);
        Assert.Equal(20, table.Bob.LifeTotal);

        using var waiting = await Replay(pending);
        Assert.Empty(waiting.LiveStack.GetAll().OfType<Spell>());
        var replayed = Assert.IsType<TriggeredAbility>(waiting.LiveStack.Top);
        Assert.Equal(firingId, replayed.Id);
        Assert.Equal(2, replayed.TriggeringCastManaSpent);

        using var finished = await Replay(facade.SaveSnapshot());
        Assert.Equal(StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true),
            StateFingerprint.Of(finished.Seats, finished.LiveStack, finished.Triggers.PendingCount, includeStackIdentity: true));

        static LiveTable Position()
        {
            var row = LiveTable.Create(new Seat(Hand: ["Shock"], Battlefield: ["Mountain", "Wastes"]),
                new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island", "Island", "Thalia, Guardian of Thraben"]));
            row.Facade.Game.Place(row.Alice, DefinitionBuild.Build(WatcherDefinition(), row.Alice), ZoneType.Battlefield);
            row.Seed = seed;
            row.KeepOpeningHands = true;
            return row;
        }

        static async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }
}
