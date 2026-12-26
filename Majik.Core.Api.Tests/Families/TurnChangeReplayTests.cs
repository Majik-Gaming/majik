using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A game saved with a turn-change spell on the stack, and one saved after it resolved, load as the game that was
/// saved (CR 611.2c).</summary>
public sealed class TurnChangeReplayTests
{
    [Theory]
    [InlineData("Heroic Intervention", 2, true)]
    [InlineData("Ranger's Guile", 3, false)]
    public async Task ASaveBeforeAndAfterItResolvesLoadsAsTheSameGame(string name, int power, bool everything)
    {
        var table = Position();
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, name);
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        GameSnapshot? waiting = null, changed = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (spell.Zone == ZoneType.Stack) waiting ??= game.SaveSnapshot();
            if (spell.Zone == ZoneType.Graveyard && changed is null)
            {
                Check(game, resolved: true);
                changed = game.SaveSnapshot();
            }
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        waiting.Should().NotBeNull();
        changed.Should().NotBeNull();
        using (var replay = await Replay(waiting!))
        {
            replay.LiveStack.Count.Should().Be(1);
            Check(replay, resolved: false);
        }
        using (var replay = await Replay(changed!))
        {
            replay.LiveStack.Count.Should().Be(0);
            Check(replay, resolved: true);
        }

        void Check(GameFacade of, bool resolved)
        {
            var bears = On(of, 0, "Grizzly Bears");
            bears.HasEffectiveKeyword("Hexproof").Should().Be(resolved);
            bears.HasEffectiveKeyword("Indestructible").Should().Be(resolved && everything);
            bears.GetEffectivePower().Should().Be(resolved ? power : 2);
            On(of, 0, "Hill Giant").HasEffectiveKeyword("Hexproof").Should().Be(resolved && everything);
            On(of, 1, "Hill Giant").HasEffectiveKeyword("Hexproof").Should().BeFalse();
        }

        LiveTable Position()
        {
            var position = LiveTable.Create(
                new Seat(Hand: [name], Battlefield: ["Forest", "Forest", "Grizzly Bears", "Hill Giant"]),
                new Seat(Battlefield: ["Hill Giant"]));
            position.KeepOpeningHands = true;
            return position;
        }

        Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
    }

    private static Permanent On(GameFacade game, int seat, string name) =>
        game.Seats[seat].Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == name);
}
