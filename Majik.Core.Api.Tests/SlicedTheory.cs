using System.Collections.Concurrent;
using System.Reflection;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests;

/// <summary>
/// majik#6458 — a <c>[Theory]</c> with a row per card, run as
/// <see cref="Slices"/> test cases instead of one. This assembly does not
/// pre-enumerate theories (<c>xunit.runner.json</c>), so a plain theory is one
/// test case: <c>--blame-hang</c> restarts its inactivity timer only when a test
/// case starts or ends, takes the first row's result as that end, and so aborts a
/// theory whose other rows run past the limit, naming no test. A slice takes
/// every <see cref="Slices"/>th row and is its own test case, in the class's own
/// collection, so the slices run one after another as the rows of a plain theory
/// do. Class, method, row names and <c>--filter</c> are those of the plain
/// theory, and the data is still read only when the theory runs.
/// <para>The slices are not given collections of their own: run side by side they
/// keep the thread pool so busy that continuations queued by finished games are
/// not run, and the games they hold piled up to 4 GB.</para>
/// <para><see cref="TheoryRowsStayBoundedGuardTests"/> fails a theory that needs
/// this attribute and lacks it, and a slice that has outgrown its bound.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Majik.Core.Api.Tests.SlicedTheoryDiscoverer", "Majik.Core.Api.Tests")]
public sealed class SlicedTheoryAttribute : TheoryAttribute
{
    /// <summary>Enough for a row per card of a 32,000 card pool within
    /// <see cref="TheoryRowsStayBoundedGuardTests.MostRowsInASlice"/>.</summary>
    public const int DefaultSlices = 64;

    public int Slices { get; set; } = DefaultSlices;

    /// <summary>The first argument of a row is a card name: a filtered run (<c>tools/card-guards.sh</c>)
    /// keeps the listed cards' rows, or the first row when none is listed.</summary>
    public bool CardRows { get; set; }
}

public sealed class SlicedTheoryDiscoverer(IMessageSink diagnosticMessageSink) : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo factAttribute)
    {
        var slices = factAttribute.GetNamedArgument<int>(nameof(SlicedTheoryAttribute.Slices));
        if (slices == 0) slices = SlicedTheoryAttribute.DefaultSlices;
        return Enumerable.Range(0, slices).Select(slice => (IXunitTestCase)new SlicedTheoryTestCase(
            diagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod, slice, slices));
    }
}

public sealed class SlicedTheoryTestCase : XunitTestCase
{
    private int _slice;
    private int _slices;

    [Obsolete("Called by the deserializer")]
    public SlicedTheoryTestCase() { }

    public SlicedTheoryTestCase(IMessageSink sink, TestMethodDisplay display, TestMethodDisplayOptions options,
        ITestMethod method, int slice, int slices)
        : base(sink, display, options, method)
    {
        _slice = slice;
        _slices = slices;
    }

    protected override string GetUniqueID() => $"{base.GetUniqueID()}-{_slice}of{_slices}";

    public override void Serialize(IXunitSerializationInfo data)
    {
        base.Serialize(data);
        data.AddValue(nameof(_slice), _slice);
        data.AddValue(nameof(_slices), _slices);
    }

    public override void Deserialize(IXunitSerializationInfo data)
    {
        _slice = data.GetValue<int>(nameof(_slice));
        _slices = data.GetValue<int>(nameof(_slices));
        base.Deserialize(data);
    }

    public override Task<RunSummary> RunAsync(IMessageSink diagnosticMessageSink, IMessageBus messageBus,
        object[] constructorArguments, ExceptionAggregator aggregator, CancellationTokenSource cancellationTokenSource) =>
        new Runner(this, _slice, _slices, constructorArguments, messageBus, aggregator, cancellationTokenSource).RunAsync();

    private sealed class Runner(IXunitTestCase testCase, int slice, int slices, object[] constructorArguments,
        IMessageBus messageBus, ExceptionAggregator aggregator, CancellationTokenSource cancellationTokenSource)
        : XunitTestCaseRunner(testCase, testCase.DisplayName, testCase.SkipReason, constructorArguments, [],
            messageBus, aggregator, cancellationTokenSource)
    {
        /// <summary>A theory's rows, read once for all its slices.</summary>
        private static readonly ConcurrentDictionary<MethodInfo, Lazy<(object[] Arguments, string? Skip)[]>> Rows = new();

        protected override async Task<RunSummary> RunTestAsync()
        {
            var summary = new RunSummary();
            (object[] Arguments, string? Skip)[] rows;
            try
            {
                rows = Rows.GetOrAdd(TestMethod, method => new Lazy<(object[], string?)[]>(() => Read(method))).Value;
                if (rows.Length == 0) throw new InvalidOperationException($"No data found for {DisplayName}");
            }
            catch (Exception failure)
            {
                var test = new XunitTest(TestCase, DisplayName);
                summary.Total++;
                summary.Failed++;
                if (!MessageBus.QueueMessage(new TestFailed(test, 0, null, failure.GetBaseException())))
                    CancellationTokenSource.Cancel();
                return summary;
            }

            for (var row = slice; row < rows.Length && !CancellationTokenSource.IsCancellationRequested; row += slices)
            {
                // As the plain theory runner does: params and optional parameters, then conversions.
                var arguments = Reflector.ConvertArguments(TestMethod.ResolveMethodArguments(rows[row].Arguments),
                    TestMethod.GetParameters().Select(p => p.ParameterType).ToArray());
                var name = TestCase.TestMethod.Method.GetDisplayNameWithArguments(DisplayName, arguments, []);
                var runner = CreateTestRunner(new XunitTest(TestCase, name), MessageBus, TestClass, ConstructorArguments,
                    TestMethod, arguments, SkipReason ?? rows[row].Skip, BeforeAfterAttributes,
                    new ExceptionAggregator(Aggregator), CancellationTokenSource);
                summary.Aggregate(await runner.RunAsync());
            }
            return summary;
        }

        private static (object[], string?)[] Read(MethodInfo method)
        {
            var rows = method.GetCustomAttributes<DataAttribute>(inherit: false)
                .SelectMany(data => data.GetData(method).Select(row => (row, (string?)data.Skip)))
                .ToArray();
            return method.GetCustomAttribute<SlicedTheoryAttribute>()!.CardRows
                ? [.. CardFilter.Current.OfOrFirst(rows, r => (string)r.row[0])]
                : rows;
        }
    }
}
