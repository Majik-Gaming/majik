using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #6076 — the cost of the definition writer over the whole pool, opt in with <c>MAJIK_WRITER_MEASURE=1</c> (and
/// <c>MAJIK_WRITER_MEASURE_OUT=&lt;file&gt;</c> for the report). It generates every row of the embedded pool, writes every
/// success, and reports the counts, a digest of the names, refusal reasons and bytes (to compare two revisions), the
/// median wall time, process CPU and allocated bytes of five runs after one warm-up, and the writer alone over the
/// written cards and over the same cards twice (the writer's work grows with its input, not with its own number of
/// writers). Remote allocation stress runs the allocation assertion on a smaller sample of the same input.
/// </summary>
[Trait("Category", "Benchmark")]
[Trait("NotAGuard", "an opt-in measurement of the whole-pool generation; the guard over the generated cards is GeneratedDefinitionGuardTests")]
public sealed class DefinitionWriterMeasurements
{
    private const string Variable = "MAJIK_WRITER_MEASURE";

    private sealed record Run(TimeSpan Wall, TimeSpan Cpu, long Allocated, TimeSpan Writer, long WriterAllocated, int Written, int Refused, string Digest, long Bytes);

    [Fact]
    public void WholePoolGeneration_IsMeasured_WhenOptedIn()
    {
        var pressure = Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_PRESSURE") == "1";
        if (!pressure && Environment.GetEnvironmentVariable(Variable) != "1") return;
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .OrderBy(c => c.Name, StringComparer.Ordinal).ToArray();

        if (pressure)
        {
            const int sampleSize = 256;
            var sample = rows.Select(row => DefinitionGenerator.Generate(row).Card).OfType<GeneratedCard>()
                .Take(sampleSize).ToArray();
            Assert.Equal(sampleSize, sample.Length);
            AssertWriterGrowth(WriterSamples(sample).ForGrowthBaseline(), WriterSamples([.. sample, .. sample]));
            return;
        }

        _ = Once(rows); // the warm-up: the families, the pool and the JIT
        var runs = Enumerable.Range(0, 5).Select(_ => Once(rows)).ToList();
        var first = runs[0];
        Assert.All(runs, r => Assert.Equal((first.Written, first.Refused, first.Digest), (r.Written, r.Refused, r.Digest)));

        var written = rows.Select(r => DefinitionGenerator.Generate(r).Card).OfType<GeneratedCard>().ToArray();
        GeneratedCard[] doubled = [.. written, .. written];
        var samples = Enumerable.Range(0, 5).Select(_ => (Once: WriterTime(written), Twice: WriterTime(doubled))).ToArray();
        var once = samples.Select(s => s.Once).Order().ElementAt(2);
        var twice = samples.Select(s => s.Twice).Order().ElementAt(2);
        var onceSamples = WriterSamples(written);
        var twiceSamples = WriterSamples(doubled);
        var onceBytes = Benchmark.Enabled ? onceSamples.ForGrowthBaseline() : onceSamples.ObservedBytes;
        var twiceBytes = Benchmark.Enabled ? AssertWriterGrowth(onceBytes, twiceSamples) : twiceSamples.ObservedBytes;

        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"rows {rows.Length}, written {first.Written}, refused {first.Refused}, bytes {first.Bytes}, digest {first.Digest}")
            .AppendLine(CultureInfo.InvariantCulture, $"wall ms {Median(runs, r => r.Wall.TotalMilliseconds):0}; cpu ms {Median(runs, r => r.Cpu.TotalMilliseconds):0}; allocated bytes {Median(runs, r => r.Allocated):0}")
            .AppendLine(CultureInfo.InvariantCulture, $"writer alone ms {Median(runs, r => r.Writer.TotalMilliseconds):0}; allocated bytes {Median(runs, r => r.WriterAllocated):0}")
            .AppendLine(CultureInfo.InvariantCulture, $"writer over the written cards: {once.TotalMilliseconds:0.00} ms, {onceBytes} bytes; over them twice: {twice.TotalMilliseconds:0.00} ms, {twiceBytes} bytes")
            .ToString();
        if (Environment.GetEnvironmentVariable(Variable + "_OUT") is { Length: > 0 } file) File.WriteAllText(file, report);
        else System.Console.Error.Write(report);

        // The writer's work grows with what it is given (at fixed number of writers), up to noise.
        if (Benchmark.Enabled)
        {
            Assert.True(twice <= once * 2.2, $"the writer takes {twice} for twice the input, {once} for one");
        }
    }

    private static long AssertWriterGrowth(long bytes, AllocationMeasurement.Samples twice) =>
        twice.AtMost(bytes * 22 / 10, $"Writer over twice the input against {bytes:N0} bytes for one.");

    private static AllocationMeasurement.Samples WriterSamples(IReadOnlyList<GeneratedCard> cards)
    {
        // A whole-pool batch always crosses a collection. Measure each small batch on its own.
        return AllocationMeasurement.Samples.Sum(cards.Chunk(16).Select(batch => AllocationMeasurement.MeasureBytes(() =>
        {
            foreach (var card in batch) GC.KeepAlive(DefinitionSource.WriteBytes(card));
        })));
    }

    private static TimeSpan WriterTime(IReadOnlyList<GeneratedCard> cards)
    {
        // A single pass takes only a few milliseconds. Amortize scheduling and GC noise.
        const int passes = 10;
        var total = 0L;
        var time = Timed(() =>
        {
            for (var pass = 0; pass < passes; pass++)
                foreach (var card in cards) total += DefinitionSource.WriteBytes(card).Length;
        });
        GC.KeepAlive(total);
        return time / passes;
    }

    private static Run Once(CardEntity[] rows)
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var written = new List<GeneratedCard>();
        var refusals = new List<string>();
        var generate = Timed(() =>
        {
            foreach (var row in rows)
            {
                var result = DefinitionGenerator.Generate(row);
                if (result.Card is null) refusals.Add(row.Name + "\0" + string.Join("\u0001", result.Refusals));
                else written.Add(result.Card);
            }
        });
        var afterGenerate = GC.GetAllocatedBytesForCurrentThread();
        var buffers = new List<byte[]>(written.Count);
        var writerTime = Timed(() =>
        {
            foreach (var card in written) buffers.Add(DefinitionSource.WriteBytes(card));
        });
        var writerAllocated = GC.GetAllocatedBytesForCurrentThread() - afterGenerate;

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var refusal in refusals) digest.AppendData(Encoding.UTF8.GetBytes(refusal + "\0"));
        var bytes = 0L;
        for (var i = 0; i < written.Count; i++)
        {
            digest.AppendData(Encoding.UTF8.GetBytes(written[i].Card + "\0"));
            digest.AppendData(buffers[i]);
            bytes += buffers[i].Length;
        }
        process.Refresh();
        return new(generate + writerTime, process.TotalProcessorTime - cpu, GC.GetAllocatedBytesForCurrentThread() - allocated,
            writerTime, writerAllocated, written.Count, refusals.Count, Convert.ToHexString(digest.GetHashAndReset()), bytes);
    }

    // The elapsed time of one piece of work, read through Benchmark so no test of the suite takes a clock of its own.
    private static TimeSpan Timed(Action work)
    {
        var elapsed = TimeSpan.Zero;
        // Within repeats the work three times when benchmarks are enabled, inflating CPU and allocations.
        Benchmark.OnceAsync(TimeSpan.MaxValue, () => { work(); return Task.CompletedTask; }, t => elapsed = t)
            .GetAwaiter().GetResult();
        return elapsed;
    }

    private static double Median(IEnumerable<Run> runs, Func<Run, double> value)
    {
        var sorted = runs.Select(value).Order().ToArray();
        return sorted[sorted.Length / 2];
    }
}
