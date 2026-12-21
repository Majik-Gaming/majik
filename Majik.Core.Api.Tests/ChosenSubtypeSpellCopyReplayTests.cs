using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class ChosenSubtypeSpellCopyReplayTests
{
    private const int Seed = 61412;

    [Fact]
    public async Task ReplayReconstructsTheLinkedChoiceAndTheCopyOfTheReturnedSpell()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var game = table.Facade;
        var source = Assert.Single(table.Alice.Zones.Hand.GetCards(), card => card.Name == "Copy Trigger Fixture");
        var bear = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        var remand = table.In(table.Bob, ZoneType.Hand, "Remand");
        (Guid Trigger, Guid Spell)? identity = null;
        GameSnapshot? onStack = null;
        GameSnapshot? afterReturn = null;

        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is TriggeredAbility { Firing.CastSpell: Spell cast } firing)
            {
                if (bear.Zone == ZoneType.Stack && onStack is null)
                {
                    identity = (firing.Id, cast.Id);
                    onStack = game.SaveSnapshot();
                }
                if (bear.Zone == ZoneType.Hand) afterReturn ??= game.SaveSnapshot();
            }
            if (prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true)
                return LiveTable.Cast(source);
            return onStack is null && prompt.LegalActions?.CastableCardIds.Contains(bear.InstanceId) == true
                ? LiveTable.Cast(bear) : null;
        }, prompt =>
        {
            if (remand.Zone != ZoneType.Hand || game.LiveStack.Top is not TriggeredAbility
                || prompt.LegalActions?.CastableCardIds.Contains(remand.InstanceId) != true) return null;
            var cast = Assert.Single(game.LiveStack.GetAll().OfType<Spell>());
            table.PreferTargets.Add(cast.Id);
            return LiveTable.Cast(remand);
        });
        Assert.Empty(table.Problems);
        Assert.NotNull(identity);
        Assert.NotNull(onStack);
        Assert.NotNull(afterReturn);
        CheckResult(game);

        foreach (var (snapshot, present) in new[] { (onStack, true), (afterReturn, false) })
        {
            using var replay = await Replay(snapshot);
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            var retained = Assert.IsType<Spell>(firing.Firing.CastSpell);
            Assert.Equal(identity.Value, (firing.Id, retained.Id));
            Assert.Same(replay.Alice, firing.Controller);
            Assert.Equal(present, replay.LiveStack.GetAll().Contains(retained));
            Assert.Equal(present ? ZoneType.Stack : ZoneType.Hand, retained.Card.Zone);
            Assert.Equal("Grizzly Bears", retained.RetainedCopyValues!.Face!.Name);
        }

        using var finished = await Replay(game.SaveSnapshot());
        CheckResult(finished);

        static void CheckResult(GameFacade facade)
        {
            Assert.Empty(facade.LiveStack.GetAll());
            Assert.Contains(facade.Alice.Zones.Hand.GetCards(), card => card.Name == "Grizzly Bears");
            var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Alice.Zones.Battlefield.GetCards(),
                card => card.Name == "Grizzly Bears"));
            Assert.True(token.IsToken);
        }

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Island", "Forest", "Forest"]),
                new Seat(Battlefield: ["Island", "Island"], Hand: ["Remand"], Library: ["Island"]));
            table.KeepOpeningHands = true;
            table.PreferNames.Add("Bear");
            var source = DefinitionBuild.Build(CardDefinition.Enchantment("Copy Trigger Fixture", "{U}")
                .WithAbility(new AsEntersChoiceDef())
                .WithAbility(new TriggeredAbilityDef(new TriggerDef.SpellCastOfChosenCreatureType(),
                    new EffectDef.CopyTriggeringSpell())), table.Alice);
            table.Facade.Game.Place(table.Alice, source, ZoneType.Hand);
            return table;
        }

        static async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }
}
