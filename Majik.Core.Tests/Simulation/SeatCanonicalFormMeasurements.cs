using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>#6031 — what renaming a copy costs beside making it, over boards of face-down permanents and about
/// 113 cards no seat can see. Run by hand with MAJIK_SEAT_MEASURE=1; asserts nothing.</summary>
[Collection(nameof(SandboxMeasurements))]
[Trait("NotAGuard", "a measurement, asserts nothing about the tree")]
public sealed class SeatCanonicalFormMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public void Renaming_ReportsTimeAndAllocationsBesideACopy()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_SEAT_MEASURE") != "1") return;
        string[] cards = ["Mountain", "Grizzly Bears", "Lightning Bolt", "Soul Warden", "Forest", "Llanowar Elves"];
        foreach (var seats in new[] { 2, 3, 5 })
        foreach (var permanents in new[] { 0, 1, 10, 50 })
        // With the libraries, and without: the second is near what step 3 renames, whose hidden cards are blank.
        foreach (var libraries in new[] { true, false })
        {
            var deck = Enumerable.Range(0, libraries ? 113 / seats + 1 : 0).Select(i => cards[i % cards.Length]).ToArray();
            using var live = new TestGame(alice: new() { Deck = deck }, bob: new() { Deck = deck },
                carol: seats >= 3 ? new() { Deck = deck } : null, dave: seats == 5 ? new() { Deck = deck } : null,
                erin: seats == 5 ? new() { Deck = deck } : null);
            for (var i = 0; i < permanents; i++)
            {
                var permanent = (Permanent)live.Place(live.Players[i % seats], "Grizzly Bears");
                using var scope = live.Game.EnterScope();
                permanent.MarkFaceDown();
            }

            Majik.Core.Game.Game Make() => GameBuilder.BuildCopy(live.Players, live.Services.Stack,
                live.Services.TurnState, live.Services.Cards).Game;

            var copy = Measure(() => 0, _ => Make());
            // A library card's behaviour is bound when first asked for, which the pass has to do: apart.
            var bound = Measure(Make, game =>
            {
                using var scope = game.EnterScope();
                foreach (var player in game.Players)
                foreach (var zone in GameStateCloner.ZoneTypes)
                foreach (Card card in player.Zones.GetZone(zone).CardsView)
                    card.MaterializeBehaviour();
            });
            var renamed = Measure(() =>
            {
                var game = Make();
                using var scope = game.EnterScope();
                foreach (var player in game.Players)
                foreach (var zone in GameStateCloner.ZoneTypes)
                foreach (Card card in player.Zones.GetZone(zone).CardsView)
                    card.MaterializeBehaviour();
                return game;
            }, game => SeatCanonicalForm.Apply(game));

            output.WriteLine(FormattableString.Invariant(
                $"[SEAT] seats={seats} facedown={permanents} libraries={libraries} copyMs={copy.Ms:F3} copyKB={copy.Bytes / 1024} bindMs={bound.Ms:F3} bindKB={bound.Bytes / 1024} renameMs={renamed.Ms:F3} renameKB={renamed.Bytes / 1024}"));
        }
    }

    // The median of warm passes of the second step alone, so that a pass the machine put aside does not decide
    // it; what the first step makes is not counted.
    private static (double Ms, long Bytes) Measure<T>(Func<T> arrange, Action<T> act)
    {
        const int warm = 100, passes = 401;
        for (var i = 0; i < warm; i++) act(arrange());
        var times = new long[passes];
        var bytes = new long[passes];
        for (var i = 0; i < passes; i++)
        {
            var given = arrange();
            var pass = i;
            // #5136 — the one timer. Once: a second rename of one copy would be another measurement.
            Benchmark.OnceAsync(TimeSpan.MaxValue, () =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    act(given);
                    bytes[pass] = GC.GetAllocatedBytesForCurrentThread() - before;
                    return Task.CompletedTask;
                }, elapsed => times[pass] = elapsed.Ticks)
                .GetAwaiter().GetResult();
        }

        Array.Sort(times);
        Array.Sort(bytes);
        return (TimeSpan.FromTicks(times[passes / 2]).TotalMilliseconds, bytes[passes / 2]);
    }
}
