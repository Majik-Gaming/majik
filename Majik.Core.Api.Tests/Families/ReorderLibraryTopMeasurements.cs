using System.Diagnostics;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Opt-in seeded CPU and allocation measurements")]
public sealed class ReorderLibraryTopMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task FiveLookedAtCards_WithOneOrderAndOneShuffleOffer()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_REORDER_MEASURE") != "1") return;
        foreach (var seats in new[] { 2, 4 })
        foreach (var librarySize in new[] { 100, 1000 })
        {
            const int runs = 10;
            for (var i = 0; i < 5; i++)
            {
                await Measure(seats, librarySize, reorder: false);
                await Measure(seats, librarySize, reorder: true);
            }

            // Compare with a spell whose resolution does nothing at the same library size. Priority and SBA work is
            // common to both games. The difference is the cost of the reorder and the two questions.
            var control = new List<(long Bytes, double CpuMs, string Fingerprint)>();
            var reorder = new List<(long Bytes, double CpuMs, string Fingerprint)>();
            for (var i = 0; i < runs; i++)
            {
                control.Add(await Measure(seats, librarySize, reorder: false));
                reorder.Add(await Measure(seats, librarySize, reorder: true));
            }
            Assert.Single(control.Select(s => s.Fingerprint).Distinct(StringComparer.Ordinal));
            Assert.Single(reorder.Select(s => s.Fingerprint).Distinct(StringComparer.Ordinal));
            var controlBytes = control.Average(s => s.Bytes);
            var totalBytes = reorder.Average(s => s.Bytes);
            output.WriteLine(FormattableString.Invariant(
                $"seats={seats} library={librarySize} bytes/game={totalBytes:F0} control={controlBytes:F0} effect={totalBytes - controlBytes:F0} cpuMs/game={reorder.Average(s => s.CpuMs):F3} control={control.Average(s => s.CpuMs):F3}"));
        }
    }

    private static async Task<(long Bytes, double CpuMs, string Fingerprint)> Measure(int seats, int librarySize, bool reorder)
    {
        const int seed = 6108;
        const int spells = 48;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var library = Enumerable.Range(0, librarySize).Select(i => ScenarioKit.Library[i % ScenarioKit.Library.Length]).ToArray();
        using var game = new TestGame(new TestSeat(Deck: library), carol: seats == 4 ? new() : null,
            dave: seats == 4 ? new() : null, seed: seed);
        var player = game.Alice;
        var definition = CardDefinition.Sorcery("Reorder Fixture", "{U}")
            .Spell(static _ => { }, reorder ? new EffectDef.ReorderLibraryTop(5, MayShuffle: true)
                : new EffectDef.Draw(new QuantityDef.Fixed(0))).Build();
        var log = new DecisionLog();
        log.Attach(game.Game);

        using var process = Process.GetCurrentProcess();
        long allocated = 0;
        var cpu = TimeSpan.Zero;
        for (var i = 0; i < spells; i++)
        {
            var card = game.Place(player, DefinitionBuild.Build(definition, player), ZoneType.Hand);
            game.AddMana(player, "U");
            Assert.True(await game.CastAsync(player, card), CardImplementation.RefusalOf(card)?.Reason);
            if (reorder)
            {
                game.Script(player).QueueChoice(options => options.Reverse().ToArray());
                game.Script(player).QueueYesNo(false);
            }

            var bytesBefore = GC.GetTotalAllocatedBytes(precise: true);
            var cpuBefore = process.TotalProcessorTime;
            await game.ResolveAsync();
            cpu += process.TotalProcessorTime - cpuBefore;
            allocated += GC.GetTotalAllocatedBytes(precise: true) - bytesBefore;
        }

        Assert.Equal(reorder ? spells : 0, log.Entries.Count(e => e.Decision is ChooseOrder<ICard> { Ordered: 5 }));
        Assert.Equal(reorder ? spells : 0, log.Entries.Count(e => e.Decision is DeclarativeChoice { Request.Description: "Shuffle your library?" }));
        Assert.Equal(librarySize, player.Zones.Library.Count);
        return (allocated, cpu.TotalMilliseconds, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }
}
