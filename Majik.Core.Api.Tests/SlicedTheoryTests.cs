using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests;

/// <summary>
/// majik#6458 — the slices of a <see cref="SlicedTheoryAttribute"/> are together
/// the plain theory: every row once, under its name, and data that is missing
/// fails. The probe class is private, so the suite does not run it.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SlicedTheoryTests
{
    [Theory]
    [InlineData(nameof(Probe.One), 1)]
    [InlineData(nameof(Probe.Few), 5)]
    [InlineData(nameof(Probe.Exactly), 64)]
    [InlineData(nameof(Probe.OneOver), 65)]
    [InlineData(nameof(Probe.Uneven), 1_001)]
    public async Task EveryRowRunsOnceUnderItsName(string probe, int rows)
    {
        var (cases, results) = await Run(probe);

        cases.Should().Be(SlicedTheoryAttribute.DefaultSlices);
        results.Should().AllBeOfType<TestPassed>();
        results.Select(r => r.Test.DisplayName).Should().BeEquivalentTo(
            Enumerable.Range(0, rows).Select(row => $"{Name(probe)}(row: {row})"));
    }

    [Fact]
    public async Task RepeatedRowsAllRun_FromEverySource_AndASkippedSourceIsSkipped()
    {
        var (_, results) = await Run(nameof(Probe.Sources));

        results.OfType<TestPassed>().Select(r => r.Test.DisplayName).Should().BeEquivalentTo(
            Enumerable.Repeat($"{Name(nameof(Probe.Sources))}(row: 7)", 3));
        results.OfType<TestSkipped>().Should().ContainSingle().Which.Reason.Should().Be("not now");
    }

    [Fact]
    public async Task ArgumentsAreConvertedAsForAPlainTheory()
    {
        var (_, results) = await Run(nameof(Probe.Converted));

        results.Should().ContainSingle().Which.Should().BeOfType<TestPassed>();
    }

    [Fact]
    public async Task AFailingRowFailsUnderItsName()
    {
        var (_, results) = await Run(nameof(Probe.Fails));

        results.OfType<TestFailed>().Should().ContainSingle()
            .Which.Test.DisplayName.Should().Be($"{Name(nameof(Probe.Fails))}(row: 70)");
        results.OfType<TestPassed>().Should().HaveCount(99);
    }

    [Theory]
    [InlineData(nameof(Probe.None), "No data found")]
    [InlineData(nameof(Probe.NoSource), "No data found")]
    [InlineData(nameof(Probe.Throws), "the source broke")]
    public async Task MissingDataFails(string probe, string message)
    {
        var (_, results) = await Run(probe);

        results.Should().NotBeEmpty();
        results.Should().AllBeOfType<TestFailed>().And.OnlyContain(r =>
            string.Join(" ", ((TestFailed)r).Messages).Contains(message));
    }

    private static string Name(string probe) => $"{typeof(Probe).FullName}.{probe}";

    private static async Task<(int Cases, IReadOnlyList<ITestResultMessage> Results)> Run(string probe)
    {
        var method = typeof(Probe).GetMethod(probe)!;
        var testMethod = new TestMethod(
            new TestClass(
                new TestCollection(new TestAssembly(Reflector.Wrap(typeof(Probe).Assembly)), null, "probe"),
                Reflector.Wrap(typeof(Probe))),
            Reflector.Wrap(method));
        var attribute = Reflector.Wrap(method.GetCustomAttributesData()
            .Single(a => a.AttributeType == typeof(SlicedTheoryAttribute)));
        var bus = new Bus();
        var cases = new SlicedTheoryDiscoverer(bus).Discover(new Options(), testMethod, attribute).ToList();
        foreach (var testCase in cases)
        {
            using var cancel = new CancellationTokenSource();
            await testCase.RunAsync(bus, bus, [], new ExceptionAggregator(), cancel);
        }

        return (cases.Count, bus.Messages.OfType<ITestResultMessage>().ToList());
    }

    private sealed class Bus : LongLivedMarshalByRefObject, IMessageBus, IMessageSink
    {
        public ConcurrentQueue<IMessageSinkMessage> Messages { get; } = new();

        public bool QueueMessage(IMessageSinkMessage message)
        {
            Messages.Enqueue(message);
            return true;
        }

        public bool OnMessage(IMessageSinkMessage message) => QueueMessage(message);

        public void Dispose()
        {
        }
    }

    private sealed class Options : ITestFrameworkDiscoveryOptions
    {
        public TValue GetValue<TValue>(string name) => default!;

        public void SetValue<TValue>(string name, TValue value)
        {
        }
    }

    // Theories xunit must not run: private, and some break a theory's rules on purpose.
#pragma warning disable xUnit1000, xUnit1003, xUnit1025
    private sealed class Probe
    {
        public static IEnumerable<object[]> Rows(int count) =>
            Enumerable.Range(0, count).Select(row => new object[] { row });

        public static IEnumerable<object[]> Broken() => throw new InvalidOperationException("the source broke");

        [SlicedTheory, MemberData(nameof(Rows), 1)]
        public void One(int row) => row.Should().BeGreaterThanOrEqualTo(0);

        [SlicedTheory, MemberData(nameof(Rows), 5)]
        public void Few(int row) => row.Should().BeGreaterThanOrEqualTo(0);

        [SlicedTheory, MemberData(nameof(Rows), 64)]
        public void Exactly(int row) => row.Should().BeGreaterThanOrEqualTo(0);

        [SlicedTheory, MemberData(nameof(Rows), 65)]
        public void OneOver(int row) => row.Should().BeGreaterThanOrEqualTo(0);

        [SlicedTheory, MemberData(nameof(Rows), 1_001)]
        public void Uneven(int row) => row.Should().BeGreaterThanOrEqualTo(0);

        [SlicedTheory, InlineData(7), InlineData(7), InlineData(7), InlineData(8, Skip = "not now")]
        public void Sources(int row) => row.Should().Be(7);

        [SlicedTheory, InlineData(5)]
        public void Converted(long row, int optional = 3) => (row + optional).Should().Be(8);

        [SlicedTheory, MemberData(nameof(Rows), 100)]
        public void Fails(int row) => row.Should().NotBe(70);

        [SlicedTheory, MemberData(nameof(Rows), 0)]
        public void None(int row) => Assert.Fail($"ran row {row}");

        [SlicedTheory]
        public void NoSource(int row) => Assert.Fail($"ran row {row}");

        [SlicedTheory, MemberData(nameof(Broken))]
        public void Throws(int row) => Assert.Fail($"ran row {row}");
    }
#pragma warning restore xUnit1000, xUnit1003, xUnit1025
}
