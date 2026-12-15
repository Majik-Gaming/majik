using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

/// <summary>
/// #5136 — a test that sleeps, waits a fixed time or times itself passes or
/// fails with the load of the machine it runs on. No test project gains such a
/// site: the ones there were are listed in <c>wall-clock-test-sites.tsv</c>,
/// which only shrinks. <see cref="WallClockScan"/> says what a site is.
/// </summary>
[Trait("Category", "Guard")]
public sealed class WallClockInTestsGuardTests
{
    private const string Table = "Majik.Core.Tests/TestSupport/wall-clock-test-sites.tsv";
    private const string Switch = "MAJIK_UPDATE_WALL_CLOCK_SITES";

    private const string TestSupport = "Majik.TestSupport";

    // The one timer: it asserts only when benchmarks are asked for.
    private const string BenchmarkHelper = "Majik.TestSupport/Benchmark.cs";

    [Fact]
    public void NoNewSiteWaitsOnTheWallClock()
    {
        var found = Scan();
        if (Environment.GetEnvironmentVariable(Switch) == "1")
        {
            File.WriteAllText(Path.Combine(Root(), Table), string.Join('\n',
                new[] { $"# kind\tfile\tcount (#5136; shrink-only; {Switch}=1)" }
                    .Concat(found.OrderBy(kv => kv.Key.Kind, StringComparer.Ordinal).ThenBy(kv => kv.Key.File, StringComparer.Ordinal)
                        .Select(kv => $"{kv.Key.Kind}\t{kv.Key.File}\t{kv.Value}"))) + "\n");
        }

        var listed = Rows(Ratchet.Working.Read(Table));

        found.Where(kv => kv.Value > listed.GetValueOrDefault(kv.Key))
            .Select(kv => $"{kv.Key.Kind} {kv.Key.File} ({kv.Value}, listed {listed.GetValueOrDefault(kv.Key)})")
            .Should().BeEmpty(
                "a test waits for the thing itself (a task, a signal) or moves a FakeTimeProvider, " +
                "and a performance check is Benchmark.Within (#5136)");
    }

    [Fact]
    public void TheTotals_OnlyFall()
    {
        // Before the list existed there is nothing to compare with: it starts here.
        Ratchet.Rises("wall-clock-test-sites", tree => Rows(tree.Read(Table) ?? Ratchet.Working.Read(Table))
                .GroupBy(kv => kv.Key.Kind, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value), StringComparer.Ordinal))
            .Should().BeEmpty("a wall-clock wait or timer in a test is removed, never added (#5136)");
    }

    [Theory]
    [InlineData("sleep", "Thread.Sleep(5);")]
    [InlineData("sleep", "Thread.Sleep(Short);")]
    [InlineData("delay", "await Task.Delay(5);")]
    [InlineData("delay", "await Task.WhenAny(pending, Task.Delay(\n    TimeSpan.FromSeconds(20)));")]
    [InlineData("delay", "await Task.Delay(TimeSpan.FromMinutes(5));")]
    [InlineData("delay", "await Task.Delay(Short);")]
    [InlineData("delay", "await Task.Delay(Brief, ct);")]
    [InlineData("delay", "const int Wait = 50; await Task.Delay(Wait);")]
    [InlineData("delay", "await Task.Delay(length);")]
    [InlineData("delay", "await Task.Delay(TimeSpan.FromMilliseconds(length));")]
    [InlineData("delay", "var pause = TimeSpan.FromMinutes(5); await Task.Delay(pause);")]
    [InlineData("delay", "await System.Threading.Tasks.Task.Delay(Hang / 100);")]
    [InlineData("delay", "await Task.Delay(Brief, TimeProvider.System, ct);")]
    [InlineData("wait", "pending.Wait(5000);")]
    [InlineData("wait", "pending.Wait(TimeSpan.FromSeconds(5));")]
    [InlineData("wait", "await pending.WaitAsync(Brief);")]
    [InlineData("wait", "engine.Result.WaitAsync(new TimeSpan(0, 0, 2), ct);")]
    [InlineData("wait", "SpinWait.SpinUntil(() => pending.IsCompleted, Short);")]
    [InlineData("wait", "var pause = TimeSpan.FromSeconds(5); await pending.WaitAsync(pause);")]
    [InlineData("wait", "await pending.WaitAsync(Brief, TimeProvider.System);")]
    [InlineData("deadline", "while (DateTime.UtcNow < deadline) { }")]
    [InlineData("deadline", "while (!pending.IsCompleted && DateTime.Now <= deadline) { }")]
    [InlineData("deadline", "var end = Environment.TickCount64 + 100; while (Environment.TickCount64 < end) { }")]
    [InlineData("deadline", "var end = Environment.TickCount + 100; do { } while (end > Environment.TickCount);")]
    [InlineData("deadline", "while (watch.Elapsed < Brief) { }")]
    [InlineData("deadline", "while (true) { var now = DateTimeOffset.UtcNow; if (now > deadline) break; }")]
    [InlineData("deadline", "var start = DateTime.UtcNow; for (;;) { if (DateTime.UtcNow - start > Brief) throw new Exception(); }")]
    [InlineData("deadline", "while (TimeProvider.System.GetUtcNow() < deadline) { }")]
    // #5190 — a source that cancels after a length (a length nobody can read counts).
    [InlineData("cancel", "using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(5000);")]
    [InlineData("cancel", "CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(Short);")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(Brief);")]
    [InlineData("cancel", "var cts = new CancellationTokenSource(); cts.CancelAfter(TimeSpan.FromSeconds(10));")]
    [InlineData("cancel", "var cts = new CancellationTokenSource(); cts.CancelAfter(Short);")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(length);")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(Hang / 100);")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30_000));")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(2 * 15_000));")]
    [InlineData("cancel", "Func<CancellationTokenSource> make = () => new CancellationTokenSource(Brief);")]
    [InlineData("cancel", "using var cts = new CancellationTokenSource(Brief, TimeProvider.System);")]
    [InlineData("cancel", "var clock = TimeProvider.System; using var cts = new CancellationTokenSource(Brief, clock);")]
    [InlineData("cancel", "using var cts = TimeProvider.System.CreateCancellationTokenSource(Brief);")]
    [InlineData("cancel", "using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(0.5));")]
    // An xunit limit under a minute.
    [InlineData("limit", "[Fact(Timeout = 10_000)] void Check() { }")]
    [InlineData("limit", "[Theory(Timeout = Short)] void Check() { }")]
    [InlineData("stopwatch", "var run = System.Diagnostics.Stopwatch.StartNew();")]
    [InlineData("stopwatch", "var run = new Stopwatch();")]
    [InlineData("stopwatch", "Stopwatch run = new();")]
    [InlineData("stopwatch", "var from = Stopwatch.GetTimestamp();")]
    public void TheScan_SeesEachShape(string kind, string code) => KindsIn(code).Should().Equal(kind);

    [Theory]
    [InlineData("await Task.Delay(Hang);")]
    [InlineData("await Task.Delay(Long, ct);")]
    [InlineData("await Task.Delay(Timeout.Infinite, ct);")]
    [InlineData("await Task.Delay(Timeout.InfiniteTimeSpan, ct);")]
    [InlineData("await Task.Delay(Brief, time);")]
    [InlineData("await Task.Delay(Brief, new FakeTimeProvider(), ct);")]
    [InlineData("await pending.WaitAsync(TimeSpan.FromMinutes(5));")]
    [InlineData("await pending.WaitAsync(Hang, ct); pending.Wait(ct); pending.Wait(0);")]
    [InlineData("var stamp = DateTime.UtcNow; for (var i = 0; i < length; i++) { var at = DateTime.UtcNow; }")]
    [InlineData("while (time.GetUtcNow() < deadline) { }")]
    [InlineData("await pending.WaitAsync(Brief, time);")]
    [InlineData("var made = new System.Text.StringBuilder(DateTime.UtcNow.ToString()); for (var i = 0; i < made.Length; i++) { }")]
    [InlineData("// Thread.Sleep(5) and Task.Delay(5)\nvar text = \"Task.Delay(5)\";")]
    // A source on a clock the test moves, or that ends only a hang (#5190).
    [InlineData("using var cts = new CancellationTokenSource(Brief, time);")]
    [InlineData("using var cts = new CancellationTokenSource(Brief, new FakeTimeProvider());")]
    [InlineData("using var cts = time.CreateCancellationTokenSource(Brief);")]
    [InlineData("using var cts = new CancellationTokenSource(Hang);")]
    [InlineData("using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));")]
    [InlineData("using var cts = new CancellationTokenSource(Long);")]
    [InlineData("using var cts = new CancellationTokenSource();")]
    [InlineData("using var cts = new CancellationTokenSource(TimeSpan.Zero);")]
    [InlineData("using var cts = new CancellationTokenSource(Timeout.InfiniteTimeSpan);")]
    [InlineData("var cts = new CancellationTokenSource(); cts.CancelAfter(Timeout.Infinite);")]
    [InlineData("var cts = new CancellationTokenSource(); cts.CancelAfter(Hang); cts.Cancel();")]
    [InlineData("using var cts = new CancellationTokenSource((Hang));")]
    [InlineData("[Fact(Timeout = 60_000)] void Check() { }")]
    [InlineData("[Fact(Timeout = Long * 5)] void Check() { }")]
    [InlineData("[Theory(Timeout = 120_000)] void Check() { }")]
    [InlineData("using var cts = new CancellationTokenSource(timeProvider: TimeProvider.System, delay: Hang);")]
    [InlineData("using var cts = new CancellationTokenSource(timeProvider: new FakeTimeProvider(), delay: Brief);")]
    [InlineData("[Fact] void Check() { }")]
    [InlineData("var options = new Options { Timeout = 5 };")]
    public void TheScan_LeavesAWaitForTheThingItself(string code) => KindsIn(code).Should().BeEmpty();

    /// <summary>Whole classes: what a helper is given and what a loop names.</summary>
    public static TheoryData<string, string[], string> Classes => new()
    {
        // A helper's length is the shortest its calls give.
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A() { Play(TimeSpan.FromSeconds(20)); Play(Hang); }"),
            ["cancel"], "the shortest call gives a short length" },
        { Class("static CancellationTokenSource After(int s) => new(TimeSpan.FromSeconds(s)); void A() { After(20); }"),
            ["cancel"], "a factory given seconds, through the unit" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); }"),
            ["cancel"], "no call: the length is unknown" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A(int n) { Play(TimeSpan.FromSeconds(n)); }"),
            ["cancel"], "a call whose length cannot be read" },
        { Class("static void Play(TimeSpan limit = default) { using var c = new CancellationTokenSource(limit); } void A() { Play(); }"),
            ["cancel"], "a default nobody can read" },
        { Class("static void Play(int ms) { using var c = new CancellationTokenSource(ms); } static void Via(int ms) => Play(ms); void A() { Via(20); }"),
            ["cancel"], "through two helpers" },
        { Class("void A() { using var c = new CancellationTokenSource(Brief); }", "class Base { protected static readonly TimeSpan Brief = TimeSpan.FromSeconds(5); }", ": Base"),
            ["cancel"], "a short static field of a base class" },
        { Class("protected virtual TimeSpan Limit => TimeSpan.FromMinutes(5); void A() { using var c = new CancellationTokenSource(Limit); }"),
            ["cancel"], "a virtual property: its length cannot be known" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A() { Play(Hang); Play(limit: TimeSpan.FromSeconds(1)); }"),
            ["cancel"], "a short length given by argument name" },
        { Class("static void Play(int ms) { using var c = new CancellationTokenSource(ms); } void A() { Play(0); Play(Timeout.Infinite); Play(30_000); }"),
            ["cancel"], "zero and infinite lengths do not mask the short caller" },
        { Class("static void Play(int ms) { using var c = new CancellationTokenSource(ms); } void A() { Play(0); Play(Timeout.Infinite); Play(60_000); }"),
            [], "every caller is zero, infinite or at least one minute" },
        { Class("static void Play(int ms) { using var c = new CancellationTokenSource(ms); } void A() { Play(60_000); Action<int> start = Play; start(5); }"),
            ["cancel"], "a method group makes the lengths unknown" },
        { Class("void A() { _ = new Base(Hang); }", """
            class Base { public Base(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } }
            class Derived : Base { public Derived() : base(TimeSpan.FromSeconds(5)) { } }
            """), ["cancel"], "a base constructor also receives a short argument from a derived constructor" },
        { Class("void A() { _ = new Base(Hang); }", """
            class Base { public Base(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } }
            class Derived() : Base(TimeSpan.FromSeconds(5)) { }
            """), ["cancel"], "a primary constructor can pass a short argument too" },
        { Class("static TimeSpan Limit => TimeSpan.FromMinutes(1); void A() { using var c = new CancellationTokenSource(Limit); }"),
            [], "a static property with a provably long bound" },
        { Class("static TimeSpan Limit { get { return TimeSpan.FromMinutes(1); } } void A() { using var c = new CancellationTokenSource(Limit); }"),
            [], "a static getter that returns a provably long bound" },
        { Class("void A() { using var c = new CancellationTokenSource(Lengths.FromMinutes(5)); }", """
            static class Lengths { public static TimeSpan FromMinutes(int n) => TimeSpan.FromMilliseconds(n); }
            """), ["cancel"], "a method on another type cannot prove a long TimeSpan" },
        { Class("[Options(Timeout = 5)] void A() { var opts = new OptionsAttribute(); opts.CancelAfter(5); }", """
            class OptionsAttribute : Attribute { public int Timeout { get; set; } public void CancelAfter(int ms) { } }
            """), [], "an unrelated method and attribute use the same names" },
        // A loop that names a method, local function or property that compares the clock.
        { Class("static bool Late(DateTime end) => DateTime.UtcNow > end; void A(DateTime end) { while (!Late(end)) { } }"),
            ["deadline"], "a method that compares the clock" },
        { Class("static void ThrowIfPast(DateTime end) { if (DateTime.UtcNow > end) throw new Exception(); } void A(DateTime end) { while (true) { ThrowIfPast(end); } }"),
            ["deadline"], "a method that throws past a time" },
        { Class("static bool Expired => Environment.TickCount64 > 5; void A() { while (!Expired) { } }"),
            ["deadline"], "a property that reads the tick count" },
        { Class("static bool Late(DateTime e) => DateTime.UtcNow > e; static bool Over(DateTime e) => Late(e); static bool Done(DateTime e) => Over(e); "
                + "void A(DateTime e) { while (!Done(e)) { } }"),
            ["deadline"], "a helper that calls a helper that calls a helper" },
        { Class("void A(DateTime e) { bool Late() => DateTime.UtcNow > e; while (!Late()) { } }"),
            ["deadline"], "a local function" },
        { Class("static bool Late(DateTime e) => DateTime.UtcNow > e; void A(DateTime e, DateTime f) { while (!Late(e) && !Late(f)) { Late(e); } }"),
            ["deadline"], "a loop counts once" },
        { Class("static bool Late(DateTime e) => DateTime.UtcNow > e; void A(DateTime e) { while (true) { for (;;) { if (Late(e)) break; } } }"),
            ["deadline"], "the nearest loop counts" },
        // Not the wall clock.
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A() { Play(Hang); Play(limit: TimeSpan.FromMinutes(2)); }"),
            [], "every call gives a minute or more, one by name" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A() { Play(Other.Long); }"),
            [], "a bound in another class" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } static void Via(TimeSpan l) => Play(l); void A() { Via(Hang); }"),
            [], "a bound through two helpers" },
        { Class("static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } void A() { Play(limit: Play2(Hang)); } static TimeSpan Play2(TimeSpan t) => t;"),
            ["cancel"], "a length a method returns cannot be read" },
        { Class("static bool Late(TimeProvider t, DateTimeOffset e) => t.GetUtcNow() > e; void A(TimeProvider t, DateTimeOffset e) { while (!Late(t, e)) { } }"),
            [], "a helper that compares a clock the test moves" },
        { Class("static bool Late(int i, int n) => i > n; void A() { while (!Late(1, 2)) { } }"),
            [], "a helper that compares plain numbers" },
        { Class("static bool Late(DateTime e) => DateTime.UtcNow > e; void A(DateTime e) { Late(e); while (e == DateTime.MinValue) { } }"),
            [], "a call outside a loop" },
        { Class("void A(DateTime e) { while (!Benchmark.Within(e)) { } }",
            "static class Benchmark { public static bool Within(DateTime e) => DateTime.UtcNow > e; }"),
            [], "Benchmark.Within holds its limit only when benchmarks are on" },
    };

    [Theory]
    [MemberData(nameof(Classes))]
    public void TheScan_ReadsAHelperAndWhatCallsGive(string source, string[] kinds, string why) =>
        SitesIn(source).Should().Equal(kinds, why);

    [Fact]
    public void TheScan_FollowsAHelperInASharedFile()
    {
        var shared = new[] { ("Shared.cs", "static class Clocks { public static bool Late(DateTime e) => DateTime.UtcNow > e; }") };

        WallClockScan.Scan([("Snippet.cs", Class("void A(DateTime e) { while (!Clocks.Late(e)) { } }"))], shared)
            .Select(kv => kv.Key.Kind).Should().Equal("deadline");
        WallClockScan.Scan(shared).Should().BeEmpty("the shared file is not scanned");
    }

    [Fact]
    public void TheScan_FollowsLengthsFromOtherFiles()
    {
        var helper = ("Helper.cs", "static class Games { public static void Play(TimeSpan limit) { using var c = new CancellationTokenSource(limit); } }");
        var longCall = ("Long.cs", "class A { void Long() => Games.Play(TimeSpan.FromMinutes(1)); }");
        var shortCall = ("Short.cs", "class B { void Short() => Games.Play(TimeSpan.FromMilliseconds(30_000)); }");

        WallClockScan.Scan([helper, longCall]).Should().BeEmpty();
        WallClockScan.Scan([helper, longCall, shortCall]).Keys.Should().Equal(("cancel", "Helper.cs"));
    }

    [Fact]
    public void TheScan_SeesTargetTypedNewThroughAGlobalAlias()
    {
        WallClockScan.Scan([
            ("Aliases.cs", "global using Source = System.Threading.CancellationTokenSource;"),
            ("Test.cs", "class Test { Source Make() => new(5000); }"),
        ]).Keys.Should().Equal(("cancel", "Test.cs"));
    }

    private static string Class(string members, string types = "", string bases = "") => $$"""
        using System.Diagnostics;
        class Other { public static readonly TimeSpan Long = TimeSpan.FromMinutes(2); }
        {{types}}
        class Snippet {{bases}}
        {
            static readonly TimeSpan Hang = TimeSpan.FromMinutes(5);
            {{members}}
        }
        """;

    private static IEnumerable<string> SitesIn(string source) =>
        WallClockScan.Scan([("Snippet.cs", source)]).SelectMany(kv => Enumerable.Repeat(kv.Key.Kind, kv.Value));

    private static IEnumerable<string> KindsIn(string body) =>
        WallClockScan.Scan([("Snippet.cs", $$"""
            using System.Diagnostics;
            using Xunit;
            class Snippet
            {
                const int Short = 50;
                const int Long = 60_000;
                static readonly TimeSpan Brief = TimeSpan.FromSeconds(5);
                static readonly TimeSpan Hang = TimeSpan.FromMinutes(5);
                async Task Run(int length, TimeProvider time, CancellationToken ct, Task pending, Stopwatch watch, DateTimeOffset deadline)
                {
                    {{body}}
                }
            }
            """)]).Keys.Select(k => k.Kind);

    private static Dictionary<(string Kind, string File), int> Rows(string? table) =>
        Ratchet.Rows(table).ToDictionary(f => (Kind: f[0], File: f[1]), f => int.Parse(f[2]));

    private static Dictionary<(string Kind, string File), int> Scan()
    {
        var projects = Directory.EnumerateDirectories(Root(), "Majik.*")
            .Select(d => Path.GetFileName(d))
            .Where(d => d.Contains(".Tests", StringComparison.Ordinal) || d == TestSupport)
            .ToList();
        var sources = projects.ToDictionary(p => p, p => Ratchet.Working.Files(p)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => (Path: f, Code: Ratchet.Working.Read(f)!))
            .ToList());

        // One compilation per project, as the build has: the harness's names are in every one.
        return projects
            .SelectMany(p => WallClockScan.Scan(
                sources[p].Where(f => f.Path != BenchmarkHelper).ToList(),
                p == TestSupport ? null : sources[TestSupport]))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test binaries");
    }
}
