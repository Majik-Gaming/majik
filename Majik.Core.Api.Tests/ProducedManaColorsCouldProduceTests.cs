using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 106.7, 106.5 — the colors a snapshot says a permanent produces are the ones its line can
/// make now (#6520), and a recorded payment from a reflecting land replays into the same game.
/// </summary>
public sealed class ProducedManaColorsCouldProduceTests
{
    private static string Colors(TestGame game, ICard card) =>
        StateSnapshotter.Snapshot(Guid.NewGuid(), 1, null, game.Alice, game.Players, game.Services.Stack,
                null, null, 0, game.Alice).Players
            .SelectMany(p => p.Battlefield.Cards)
            .Single(c => c.InstanceId == card.InstanceId)
            .ProducedManaColors;

    [Fact]
    public void AnExoticOrchard_ShowsOnlyTheUsableColors()
    {
        using var game = new TestGame();
        var orchard = game.Place(game.Alice, "Exotic Orchard");
        Colors(game, orchard).Should().BeEmpty();

        game.Place(game.Bob, "Forest");

        Colors(game, orchard).Should().Be("G");
    }

    [Fact]
    public void AFellwarStone_ShowsTheUsableColors_WhileItIsTapped()
    {
        using var game = new TestGame();
        var stone = (Permanent)game.Place(game.Alice, "Fellwar Stone");
        game.Place(game.Bob, "Mountain");
        stone.Tap();

        Colors(game, stone).Should().Be("R");
    }

    [Fact]
    public void ACommandTower_ShowsItsCommandersColors()
    {
        using var game = new TestGame(
            alice: new(Commanders: ["Brago, King Eternal"]),
            bob: new(Commanders: ["Krenko, Mob Boss"]),
            format: GameFormat.Commander);
        var tower = game.Place(game.Alice, "Command Tower");

        Colors(game, tower).Should().Be("WU");
    }

    [Fact]
    public async Task ARecordedPaymentFromAReflectingLand_IsReplayedIntoTheSameGame()
    {
        var script = new List<BotDecisionRecord>();
        string recorded;
        using (DeterministicIdScope.Push(new DeterministicIdSource(6520)))
        {
            using var live = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
            var bears = Arrange(live);
            live.SetAgent(live.Alice, new RecordingPlayerAgent(new HeuristicBotAgent(), record =>
            {
                script.Add(record);
                return Task.CompletedTask;
            }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 1);
            bears.Zone.Should().Be(ZoneType.Battlefield, "Pool and Orchard make {G} and the second mana");
            recorded = Fingerprint(live);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6520));
        using var replayed = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
        var again = Arrange(replayed);
        var reader = new ScriptedPlayerAgent(script);
        replayed.SetAgent(replayed.Alice, reader);
        await replayed.PlayOnAsync(replayed.Alice, turn: 1, lastTurn: 1);

        reader.Consumed.Should().Be(script.Count);
        again.Zone.Should().Be(ZoneType.Battlefield);
        Fingerprint(replayed).Should().Be(recorded);
    }

    private static Card Arrange(TestGame game)
    {
        game.Place(game.Alice, "Reflecting Pool");
        game.Place(game.Alice, "Exotic Orchard");
        game.Place(game.Bob, "Forest");
        return game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
    }

    private static string Fingerprint(TestGame game) => StateFingerprint.Of(
        game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
}
