using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.BotReplay;

/// <summary>CR 601.2 — a bot's cast of a card it was permitted to play from
/// exile is recorded, and a replay of the stream makes the same game.</summary>
public sealed class ExileCastReplayTests
{
    [Fact]
    public async Task ARecordedCastFromExile_IsReplayedIntoTheSameGame()
    {
        var script = new List<BotDecisionRecord>();
        string recorded;
        using (DeterministicIdScope.Push(new DeterministicIdSource(5835)))
        {
            using var live = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
            var bears = Arrange(live);
            live.SetAgent(live.Alice, new RecordingPlayerAgent(
                new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()), record =>
                {
                    script.Add(record);
                    return Task.CompletedTask;
                }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 1);
            bears.Zone.Should().Be(ZoneType.Battlefield, "the bot cast it from exile");
            recorded = Fingerprint(live);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5835));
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
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
        ExilePlayPermission.Grant(bears, game.Alice, PermittedCastPrice.ItsManaCost);
        return bears;
    }

    private static string Fingerprint(TestGame game) => StateFingerprint.Of(
        game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
}
