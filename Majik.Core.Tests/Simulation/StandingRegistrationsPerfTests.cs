using System.Diagnostics;
using FluentAssertions;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5822 — what a copy of a game with standing registrations costs: the bot's
/// search makes one per node. Allocation per copy is the guard; CPU is printed
/// (<c>MAJIK_FORK_MEASURE=1</c>), never asserted.
/// </summary>
[Collection(nameof(SandboxMeasurements))]
public sealed class StandingRegistrationsPerfTests(ITestOutputHelper output)
{
    private static readonly string[] Vanilla =
        ["Grizzly Bears", "Hill Giant", "Craw Wurm", "Memnite", "Savannah Lions", "Forest"];

    private static readonly string[] HeavyAlice =
        ["Blood Moon", "Leyline of the Void", "Monastery Swiftspear", "Laboratory Maniac", "Propaganda", "Anthem of Champions"];

    private static readonly string[] HeavyBob =
        ["Monastery Swiftspear", "Pithing Needle", "Teferi, Time Raveler", "Leyline of Sanctity", "Ghostly Prison", "Stony Silence"];

    /// <summary>A board of real cards: "plain" is twelve permanents that register
    /// nothing, "heavy" twelve that do, "libraries" the heavy board with a
    /// 60-card library a seat holding twenty lands that enter tapped.</summary>
    private static TestGame Board(string board, int seats)
    {
        var deck = board == "libraries"
            ? Enumerable.Repeat("Bloodfell Caves", 20).Concat(Enumerable.Repeat("Forest", 40)).ToArray()
            : Enumerable.Repeat("Forest", 20).ToArray();
        var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck), carol: seats == 3 ? new(Deck: deck) : null);
        foreach (var name in board == "plain" ? Vanilla : HeavyAlice) game.Place(game.Alice, name);
        foreach (var name in board == "plain" ? Vanilla : HeavyBob) game.Place(game.Bob, name);
        return game;
    }

    private static Action Forks(TestGame game) => () => _ = SandboxGame.From(game.Players, new GameRandom(1),
        _ => new DeterministicBotAgent(), game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static double KilobytesPerFork(Action fork)
    {
        for (var i = 0; i < 20; i++) fork();
        const int n = 100;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < n; i++) fork();
        return (GC.GetAllocatedBytesForCurrentThread() - before) / 1024.0 / n;
    }

    [Theory]
    [Trait("Category", "Measurement")]
    [InlineData("plain", 2)]
    [InlineData("heavy", 2)]
    [InlineData("heavy", 3)]
    [InlineData("libraries", 3)]
    public void Forks_ReportCpuAndAllocations(string board, int seats)
    {
        if (Environment.GetEnvironmentVariable("MAJIK_FORK_MEASURE") != "1") return;
        using var game = Board(board, seats);
        var fork = Forks(game);
        var kilobytes = KilobytesPerFork(fork);

        // Enough copies for the tiered compiler to settle, then the median of
        // several blocks: process time includes whatever else the runtime does.
        for (var i = 0; i < 3000; i++) fork();
        using var process = Process.GetCurrentProcess();
        // A block is long enough that the process clock's 16 ms tick is under 2% of it.
        const int blocks = 5, forks = 5000;
        var times = new double[blocks];
        var walls = new double[blocks];
        for (var block = 0; block < blocks; block++)
        {
            var cpu = process.TotalProcessorTime;
            var wall = Stopwatch.StartNew();
            for (var i = 0; i < forks; i++) fork();
            times[block] = (process.TotalProcessorTime - cpu).TotalMilliseconds / forks;
            walls[block] = wall.Elapsed.TotalMilliseconds / forks;
        }
        Array.Sort(times);
        Array.Sort(walls);
        var milliseconds = times[blocks / 2];

        var line = FormattableString.Invariant(
            $"[STANDING-PERF] board={board} seats={seats} kb={kilobytes:F1} cpuMs={milliseconds:F4} wallMs={walls[blocks / 2]:F4}");
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("MAJIK_FORK_MEASURE_FILE") is { } file)
            File.AppendAllText(file, line + Environment.NewLine);
    }

    /// <summary>The guard on what carrying registrations costs: allocation per
    /// copy of the heavy two-seat board, about twice what it was when added.</summary>
    [Fact]
    public void ACopyWithStandingRegistrations_AllocatesWithinItsBudget()
    {
        using var game = Board("heavy", 2);

        var kilobytes = KilobytesPerFork(Forks(game));

        output.WriteLine($"[PERF] a copy with standing registrations allocates {kilobytes:F1} KB");
        kilobytes.Should().BeLessThan(BudgetKb);
    }

    private const double BudgetKb = 520; // 260 KB measured at #5822
}
