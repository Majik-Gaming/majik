using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReturnTargetSpellReplayTests
{
    [Fact]
    public async Task SaveAndReplaySeeTheOriginalWaitingDuringRetargetAndInItsOwnersHandAfterwards()
    {
        const int seed = 352984;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var game = table.Facade;
        var reversal = table.In(table.Alice, ZoneType.Hand, ReturnTargetSpellInAGameTests.Reversal);
        var shock = table.In(table.Bob, ZoneType.Hand, "Shock");
        var other = table.In(table.Bob, ZoneType.Hand, "Dark Ritual");
        GameSnapshot? pending = null;
        Guid originalId = default;
        table.TargetAnswer = prompt =>
        {
            if (game.LiveStack.CurrentlyResolving is Spell resolving && ReferenceEquals(reversal, resolving.Card))
            {
                pending ??= game.SaveSnapshot();
                return new ChooseTargetsCommand([table.Bob.Id]);
            }
            return null;
        };

        await table.RunAsync(prompt =>
        {
            if (prompt.LegalActions?.CastableCardIds.Contains(reversal.InstanceId) != true || other.Zone != ZoneType.Stack)
                return null;
            originalId = game.LiveStack.GetAll().OfType<Spell>().Single(spell => ReferenceEquals(spell.Card, shock)).Id;
            table.PreferTargets.Insert(0, originalId);
            return LiveTable.Cast(reversal);
        }, prompt =>
        {
            if (originalId == default && prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true)
            {
                table.PreferTargets.Insert(0, table.Alice.Id);
                return LiveTable.Cast(shock);
            }
            return shock.Zone == ZoneType.Stack && prompt.LegalActions?.CastableCardIds.Contains(other.InstanceId) == true
                ? LiveTable.Cast(other) : null;
        });
        table.Problems.Should().BeEmpty();
        pending.Should().NotBeNull();
        CheckResult(game);

        using var replay = await Replay(pending!);
        replay.LiveStack.CurrentlyResolving.Should().BeOfType<Spell>().Which.Card.Name.Should().Be(reversal.Name);
        replay.LiveStack.GetAll().OfType<Spell>().Select(spell => spell.Card.Name).Should().Equal("Shock", "Dark Ritual");
        replay.LiveStack.GetAll().OfType<Spell>().First().Id.Should().Be(originalId);
        using var finished = await Replay(game.SaveSnapshot());
        CheckResult(finished);

        static LiveTable Position()
        {
            var position = LiveTable.Create(
                new Seat(Hand: [ReturnTargetSpellInAGameTests.Reversal], Battlefield: ["Island", "Island", "Murmuring Mystic"]),
                new Seat(Hand: ["Shock", "Dark Ritual"], Battlefield: ["Mountain", "Swamp"]));
            position.Seed = seed;
            position.KeepOpeningHands = true;
            return position;
        }

        static void CheckResult(GameFacade facade)
        {
            facade.LiveStack.GetAll().Should().BeEmpty();
            facade.Bob.Zones.Hand.GetCards().Should().ContainSingle(card => card.Name == "Shock");
            facade.Bob.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == "Dark Ritual");
            facade.Bob.LifeTotal.Should().Be(18);
            facade.Alice.LifeTotal.Should().Be(20);
            facade.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(card => card.Name == "Bird Illusion Token");
        }

        static async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }
}
