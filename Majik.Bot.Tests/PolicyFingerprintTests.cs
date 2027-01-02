using System.Security.Cryptography;
using System.Text;
using Majik.Bot.Probes;
using Majik.Bot.Tests.BotPlay;
using Majik.Bot.Tests.FullGameGate;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Opt-in behavior comparison. Run the same seed selection on each revision and compare the reports.</summary>
[Trait("NotAGuard", "Opt-in comparison of seeded games against another revision")]
public sealed class PolicyFingerprintTests
{
    [Fact]
    public async Task RecordSeededGameFingerprints()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_POLICY_REPORT") is not { } report) return;
        var repo = EmbeddedCardRepository.Shared;
        var results = new List<string>();
        if (Environment.GetEnvironmentVariable("MAJIK_COMMANDER_PRECON_FILE") is { } fixture)
        {
            var stock = (await StockCommanderLists.ReadAsync(fixture)).Decks;
            for (var seed = 0; seed < 2; seed++)
                foreach (var seats in new[] { 2, 4 })
                    for (var start = 0; start < stock.Count; start++)
                        await Both("stock", GameFormat.Commander, stock, start, seats, seed);
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("MAJIK_POLICY_POOL_GAMES"), out var count) && count > 0)
        {
            var playable = DeckGenerator.PlayablePool(repo);
            await File.WriteAllLinesAsync(report + ".cards", playable.Select(card => card.Name).Order(StringComparer.Ordinal));
            await File.WriteAllTextAsync(report + ".catalog", repo.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var pool = DeckGenerator.Generate(playable, repo, cycleSeed: 135);
            for (var seed = 0; seed < count; seed++)
            {
                var seats = seed % 2 == 0 ? 2 : 4;
                var decks = (seats == 2 ? pool.TwoPlayer : pool.Commander)
                    .GroupBy(deck => deck.Format).First(group => group.Count() >= seats)
                    .Select(deck => new CommanderGateDeck(deck.Name, deck.List)).ToArray();
                var format = seats == 4 ? GameFormat.Commander : pool.TwoPlayer.First(deck => deck.Name == decks[0].Name).Format;
                await Both("pool", format, decks, seed, seats, seed);
            }
        }
        Assert.NotEmpty(results);
        await File.WriteAllLinesAsync(report, results);

        async Task Both(string suite, GameFormat format, IReadOnlyList<CommanderGateDeck> decks, int start, int seats, int seed)
        {
            var table = Enumerable.Range(0, seats).Select(i => decks[(start + i) % decks.Count]).ToArray();
            foreach (var client in new[] { false, true })
            {
                using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
                using var facade = GameFacade.Create(new GameSetup(
                    table.Select((deck, i) => SeatSetup.FromDeckList($"Seat {i}", deck.List, repo)).ToArray(), repo,
                    new GameOptions { Format = format, UnprovedCardsArePlayable = false }));
                for (var i = 0; i < seats; i++)
                {
                    var player = facade.Seats[i];
                    facade.ReplaceAgent(player.Id, client
                        ? FullGameGateRunner.CreateAgent(player, table[i].Name, seed)
                        : new HeuristicBotAgent(cardRepository: repo));
                }
                using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var players = facade.Seats.ToArray();
                var game = players[0].Game!;
                void Stamp() => trace.AppendData(Encoding.UTF8.GetBytes(
                    StateFingerprint.Of(players, game.Services.Stack, game.Services.Triggers.PendingCount)));
                var events = 0;
                facade.EventBus.SubscribeAll(e =>
                {
                    events++;
                    if (e is StepStartedEvent) Stamp();
                });
                var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
                {
                    await facade.StartFullGameAsync(firstPlayerSlot: GameFacade.FirstPlayerSlot(seed, seats),
                        maxTurns: suite == "stock" ? 100 : 30, rng: new GameRandom(seed));
                    await facade.FullGameTask!;
                });
                var result = await facade.FullGameTask!;
                Stamp();
                var winner = Array.IndexOf(players, result.Winner);
                results.Add($"{suite} {client} {seats} {start} {seed} {result.TurnsPlayed} {winner} {events} {Convert.ToHexString(trace.GetHashAndReset())}");
                await File.AppendAllLinesAsync(report + ".progress", [results[^1] + $" {bytes} bytes"]);
            }
        }
    }
}
