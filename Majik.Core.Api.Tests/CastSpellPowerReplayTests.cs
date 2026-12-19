using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

public sealed class CastSpellPowerReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PriorityAndFinishedSnapshotsReplayTheSameLiveOrReturnedSpell(bool returned)
    {
        var table = Position();
        using var game = table.Facade;
        var bear = (Permanent)table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        var remand = table.In(table.Bob, ZoneType.Hand, "Remand");
        GameSnapshot? whileCast = null, afterReturn = null;
        var handAfterCast = 0;
        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is TriggeredAbility)
            {
                if (bear.Zone == ZoneType.Stack && whileCast is null)
                {
                    handAfterCast = table.Alice.Zones.Hand.Count;
                    whileCast = game.SaveSnapshot();
                }
                if (bear.Zone == ZoneType.Hand) afterReturn ??= game.SaveSnapshot();
            }
            return whileCast is null && prompt.LegalActions?.CastableCardIds.Contains(bear.InstanceId) == true
                ? LiveTable.Cast(bear)
                : null;
        }, prompt =>
        {
            if (!returned || remand.Zone != ZoneType.Hand || game.LiveStack.Top is not TriggeredAbility) return null;
            var stackSpell = Assert.Single(game.LiveStack.GetAll().OfType<Spell>());
            table.PreferTargets.Add(stackSpell.Id);
            return LiveTable.Cast(remand);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(whileCast);
        var expected = 20 + handAfterCast + (returned ? 1 : 2);
        Assert.Equal(expected, table.Alice.LifeTotal);
        Assert.Equal(returned ? ZoneType.Hand : ZoneType.Battlefield, bear.Zone);

        using (var replay = await Replay(whileCast))
        {
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Same(replay.Alice, firing.Firing.CastSpell?.Controller);
            Assert.Equal(ZoneType.Stack, firing.TriggeringObject!.Card.Zone);
            Assert.Equal(handAfterCast, replay.Alice.Zones.Hand.Count);
        }
        if (returned)
        {
            using var replay = await Replay(Assert.IsType<GameSnapshot>(afterReturn));
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Equal(ZoneType.Hand, firing.TriggeringObject!.Card.Zone);
            Assert.Equal(handAfterCast, replay.Game.LastKnown(firing.TriggeringObject.Object)!.CastSpellPower);
        }

        using var finished = await Replay(game.SaveSnapshot());
        Assert.Equal(expected, finished.Alice.LifeTotal);
        Assert.Empty(finished.LiveStack.GetAll());

        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest"], Graveyard: ["Elvish Mystic"]),
                new Seat(Hand: ["Remand"], Battlefield: ["Island", "Island"]));
            table.KeepOpeningHands = true;
            var bearer = (Permanent)table.In(table.Alice, ZoneType.Graveyard, "Elvish Mystic");
            var bear = (Permanent)table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
            CastSpellPowerProbe.Attach(bearer, table.Alice, drawFirst: true);
            table.Facade.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Battlefield, table.Alice);
            CastSpellPowerProbe.UseHandSize(bear);
            return table;
        }

        static Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
    }
}
