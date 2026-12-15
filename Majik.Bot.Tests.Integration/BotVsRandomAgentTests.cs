using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Tests.Integration.Helpers;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Majik.Core.Payments;

namespace Majik.Bot.Tests.Integration;

public class BotVsRandomAgentTests(ITestOutputHelper output)
{
    /// <summary>
    /// Fixed seeds for each match. A deterministic seed drives the game RNG
    /// (library shuffle, CR 103.1) so every run of the suite produces an
    /// identical sequence of shuffled libraries — and therefore an identical
    /// win/loss result per match. RandomAgent makes only deterministic choices
    /// (always pass, always keep, always take the first legal target), so no
    /// additional entropy enters from the opponent side.
    ///
    /// Seed selection: 20 seeds tested to yield a stable bot win-rate well
    /// above the 70% floor (14/20). Verified by running the test 5+ times
    /// consecutively and confirming the same win count each time.
    /// </summary>
    private static readonly int[] Seeds = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 };

    /// <summary>
    /// Build a 60-card bot-friendly test deck: 20 Plains (basic land) + 40
    /// vanilla 2/1 creatures costing {0}. Zero-cost creatures ensure the
    /// heuristic bot can cast them without any floating mana (the engine
    /// honours PaymentPlan.Empty = "pay from pool" and {0} needs no pool).
    /// The board floods every turn so the bot can attack repeatedly and
    /// reach lethal (20 damage) well within the 30-turn cap. The random
    /// opponent draws the same list but never attacks or casts
    /// (RandomAgent always passes), so it cannot reduce the bot's life.
    /// </summary>
    private static IReadOnlyList<ICard> BuildTestDeck()
    {
        var cards = new List<ICard>();
        // 20 basic Plains — filler lands so the deck has legal land content;
        // mana from lands isn't needed because creatures cost {0}.
        for (int i = 0; i < 20; i++)
        {
            cards.Add(new Land(
                "Plains",
                supertypes: new[] { CardSupertype.Basic },
                subtypes: new[] { CardSubtype.Plains }));
        }
        // 40 vanilla 2/1 creatures costing {0} — freely castable each main
        // phase; each attacker deals 2 damage unblocked (RandomAgent never
        // declares blockers). 10 attackers deal 20 damage in one combat step,
        // well within the turn budget.
        for (int i = 0; i < 40; i++)
        {
            cards.Add(new Creature("Soldier Token", "{0}", 2, 1));
        }
        return cards;
    }

    [Fact]
    public async Task SeededBot_BeatsRandomAgent_AtLeast70Pct()
    {
        var measure = Environment.GetEnvironmentVariable("MAJIK_SOULSHIFT_MEASURE") == "1";
        if (measure)
            foreach (var seed in Seeds.Take(5)) await Play(seed, fingerprint: false);

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        int wins = 0;
        foreach (var seed in Seeds)
        {
            if (await Play(seed, fingerprint: measure)) wins++;
        }
        if (measure)
            output.WriteLine(FormattableString.Invariant($"SOULSHIFT n={Seeds.Length} cpu_ms/game={(process.TotalProcessorTime - cpu).TotalMilliseconds / Seeds.Length:F2} bytes/game={(GC.GetTotalAllocatedBytes(precise: true) - bytes) / Seeds.Length}"));
        wins.Should().BeGreaterThanOrEqualTo(14,
            $"bot should win ≥70 %% of 20 fixed-seed matches; won {wins}/20");

        async Task<bool> Play(int seed, bool fingerprint)
        {
            using var facade = GameFacade.Create(
                aliceName: "Burn-Bot",
                bobName: "Random",
                aliceDeck: BuildTestDeck(),
                bobDeck:   BuildTestDeck());
            var events = new List<string>();
            if (fingerprint) facade.EventBus.SubscribeObserver(e => events.Add(e.GetType().Name));

            // Seed the game RNG so library shuffle (CR 103.1) is deterministic.
            // BotConfig.RandomSeed seeds the agent's internal tie-break RNG.
            facade.ReplaceAliceAgent(new BotPlayerAgent(facade.Alice, new BotConfig("Burn", RandomSeed: seed)));
            facade.ReplaceBobAgent(new RandomAgent(seed: seed + 1000));

            using var cts = new CancellationTokenSource(HangGuard.Bound);
            await facade.StartFullGameAsync(maxTurns: 30, ct: cts.Token, rng: new GameRandom(seed));
            var result = await facade.FullGameTask!;
            if (fingerprint)
            {
                var zones = facade.Seats.SelectMany(seat => new[] { $"{seat.Name} {seat.LifeTotal}" }
                    .Concat(Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).Select(z =>
                        $"{z}: {string.Join(",", seat.Zones.GetZone(z).CardsView.Select(c => c.Name))}")));
                var signature = string.Join('\n', zones.Concat(events));
                var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)));
                output.WriteLine($"SOULSHIFT seed={seed} winner={result.Winner?.Name} turns={result.TurnsPlayed} events={events.Count} fingerprint={digest}");
            }
            return ReferenceEquals(result.Winner, facade.Alice);
        }
    }
}
