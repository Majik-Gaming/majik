using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Bot;
using Majik.Bot.Decks;
using Majik.Bot.Tests.Integration.Helpers;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.Integration;

/// <summary>
/// #5665 step 2, the plan's performance bound: the mana a player has spent on spells this turn is one integer added in
/// <c>BecomeCast</c> (CR 700.14) and read only by a permanent that has an expend trigger. Opt in with
/// <c>MAJIK_EXPEND_MEASURE=1</c>: seeded bot games of two decks with no expend card, and of one deck with several, in warm
/// passes; per pass the process CPU and the bytes allocated for each game, and a fingerprint of each game's outcome. The
/// numbers are compared on <c>main</c> and on the branch. Games without expend cards must have the same fingerprints.
/// </summary>
[Trait("NotAGuard", "an opt-in measurement")]
public sealed class ExpendMeasurementTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();
    private static readonly int[] Seeds = [1, 2, 3, 4, 5, 6, 7, 8];
    private const int Passes = 4;

    private static IReadOnlyList<ICard> ExpendDeck()
    {
        var names = new List<string>();
        names.AddRange(Enumerable.Repeat("Mountain", 12));
        names.AddRange(Enumerable.Repeat("Forest", 12));
        foreach (var name in new[] { "Wandertale Mentor", "Bark-Knuckle Boxer", "Brambleguard Veteran", "Junkblade Bruiser", "Roughshod Duo" })
            names.AddRange(Enumerable.Repeat(name, 4));
        names.AddRange(Enumerable.Repeat("Lightning Bolt", 8));
        names.AddRange(Enumerable.Repeat("Hill Giant", 8));
        return [.. names.Select(n => DeckCardShellBuilder.Build(Repo.GetByName(n)!))];
    }

    [Fact]
    public async Task BotGames_WithAndWithoutExpendCards_AreMeasured()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_EXPEND_MEASURE") != "1") return;

        await Measure("burn-vs-boros (no expend card)", () => (DeckLoader.LoadReal("Burn", Repo), DeckLoader.LoadReal("BorosEnergy", Repo)));
        await Measure("expend mirror (20 expend cards a side)", () => (ExpendDeck(), ExpendDeck()));
    }

    private async Task Measure(string label, Func<(IReadOnlyList<ICard>, IReadOnlyList<ICard>)> decks)
    {
        using var process = Process.GetCurrentProcess();
        for (var pass = 1; pass <= Passes; pass++)
        {
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            var prints = new List<string>();
            foreach (var seed in Seeds) prints.Add(await Play(seed, decks));
            output.WriteLine(FormattableString.Invariant(
                $"EXPEND {label} pass={pass} cpu_ms/game={(process.TotalProcessorTime - cpu).TotalMilliseconds / Seeds.Length:F1} bytes/game={(GC.GetTotalAllocatedBytes(precise: true) - bytes) / Seeds.Length}"));
            if (pass == Passes) foreach (var print in prints) output.WriteLine($"EXPEND {label} {print}");
        }
    }

    private static async Task<string> Play(int seed, Func<(IReadOnlyList<ICard>, IReadOnlyList<ICard>)> decks)
    {
        var (aliceDeck, bobDeck) = decks();
        using var facade = GameFacade.Create(aliceName: "A", bobName: "B", aliceDeck: aliceDeck, bobDeck: bobDeck, cardRepo: Repo);
        var events = new List<string>();
        facade.EventBus.SubscribeObserver(e => events.Add(e.GetType().Name));
        facade.ReplaceAliceAgent(new BotPlayerAgent(facade.Alice, new BotConfig("Burn", RandomSeed: seed)));
        facade.ReplaceBobAgent(new BotPlayerAgent(facade.Bob, new BotConfig("BorosEnergy", RandomSeed: seed + 1000)));
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await facade.StartFullGameAsync(maxTurns: 20, ct: cts.Token, rng: new GameRandom(seed));
        var result = await facade.FullGameTask!;
        var zones = facade.Seats.SelectMany(seat => new[] { $"{seat.Name} {seat.LifeTotal}" }
            .Concat(Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).Select(z =>
                $"{z}: {string.Join(",", seat.Zones.GetZone(z).CardsView.Select(c => c.Name))}")));
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', zones.Concat(events)))));
        return $"seed={seed} winner={result.Winner?.Name} turns={result.TurnsPlayed} events={events.Count} fingerprint={digest[..16]}";
    }
}
