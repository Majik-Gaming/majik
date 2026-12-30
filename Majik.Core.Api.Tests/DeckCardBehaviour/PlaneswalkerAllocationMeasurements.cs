using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[CollectionDefinition(nameof(PlaneswalkerMeasurementCollection), DisableParallelization = true)]
public sealed class PlaneswalkerMeasurementCollection;

[Collection(nameof(PlaneswalkerMeasurementCollection))]
public sealed class PlaneswalkerAllocationMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task WarmFourSeatGameWithoutEitherPlaneswalkerReportsAllocationAndState()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_PLANESWALKER_MEASURE") != "1") return;

        foreach (var seed in new[] { 19, 31 })
        {
            var reference = await Play(seed);
            var passes = new long[5];
            for (var pass = 0; pass < passes.Length; pass++)
            {
                using var game = Position(seed);
                passes[pass] = await AllocationMeasurement.ObserveProcessBytesAsync(
                    async () => await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5));
                Fingerprint(game).Should().Be(reference);
            }

            output.WriteLine($"Seed {seed} state {reference} median bytes {passes.Order().ElementAt(2)} "
                + $"(passes {string.Join(", ", passes)})");
        }

        static TestGame Position(int seed)
        {
            var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 16).ToArray());
            var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
            foreach (var player in game.Players)
            {
                for (var card = 0; card < 7; card++) game.Place(player, "Grizzly Bears", ZoneType.Hand);
                for (var land = 0; land < 5; land++) game.Place(player, "Forest");
                game.Place(player, "Hill Giant");
                game.SetAgent(player, new HeuristicBotAgent());
            }

            game.SetTurn(game.Alice);
            return game;
        }

        static async Task<string> Play(int seed)
        {
            using var game = Position(seed);
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5);
            return Fingerprint(game);
        }

        static string Fingerprint(TestGame game)
        {
            var state = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var withoutInstanceIds = Regex.Replace(state, @"#[0-9a-f]{6}\b", string.Empty, RegexOptions.CultureInvariant);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(withoutInstanceIds)))[..16];
        }
    }
}
