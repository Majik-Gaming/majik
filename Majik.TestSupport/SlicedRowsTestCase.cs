using System.Collections.Concurrent;
using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.TestSupport;

/// <summary>Runs the same data rows as a theory, in one or more slices. A release check
/// runs only the selected card rows and reports when a populated source has no match.</summary>
public sealed class SlicedRowsTestCase : XunitTestCase
{
    private int _slice;
    private int _slices;
    private bool _cardRows;

    [Obsolete("Called by the deserializer")]
    public SlicedRowsTestCase() { }

    public SlicedRowsTestCase(IMessageSink sink, TestMethodDisplay display, TestMethodDisplayOptions options,
        ITestMethod method, int slice, int slices, bool cardRows)
        : base(sink, display, options, method)
    {
        _slice = slice;
        _slices = slices;
        _cardRows = cardRows;
    }

    protected override string GetUniqueID() => $"{base.GetUniqueID()}-{_slice}of{_slices}";

    public override void Serialize(IXunitSerializationInfo data)
    {
        base.Serialize(data);
        data.AddValue(nameof(_slice), _slice);
        data.AddValue(nameof(_slices), _slices);
        data.AddValue(nameof(_cardRows), _cardRows);
    }

    public override void Deserialize(IXunitSerializationInfo data)
    {
        _slice = data.GetValue<int>(nameof(_slice));
        _slices = data.GetValue<int>(nameof(_slices));
        _cardRows = data.GetValue<bool>(nameof(_cardRows));
        base.Deserialize(data);
    }

    public override Task<RunSummary> RunAsync(IMessageSink diagnosticMessageSink, IMessageBus messageBus,
        object[] constructorArguments, ExceptionAggregator aggregator, CancellationTokenSource cancellationTokenSource) =>
        new Runner(this, _slice, _slices, _cardRows, constructorArguments, messageBus, aggregator, cancellationTokenSource).RunAsync();

    private sealed class Runner(IXunitTestCase testCase, int slice, int slices, bool cardRows, object[] constructorArguments,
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
                rows = Rows.GetOrAdd(TestMethod, method => new Lazy<(object[], string?)[]>(
                    () => SelectRows(method, DisplayName, cardRows))).Value;
                if (rows.Length == 0) return slice == 0 ? NoMatchingCard() : summary;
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

        private RunSummary NoMatchingCard()
        {
            var test = new XunitTest(TestCase, DisplayName);
            var output = $"{CardFilter.NoMatchingCard} for {DisplayName}{Environment.NewLine}";
            var messages = new IMessageSinkMessage[]
            {
                new TestStarting(test),
                new TestPassed(test, 0, output),
                new TestFinished(test, 0, output),
            };
            foreach (var message in messages)
                if (!MessageBus.QueueMessage(message)) CancellationTokenSource.Cancel();
            return new RunSummary { Total = 1 };
        }

        private static string CardName(object[] arguments) =>
            arguments is [string { Length: > 0 } name, ..] ? name
                : throw new InvalidOperationException("The first argument of a card row must be its name.");

        private static (object[], string?)[] SelectRows(MethodInfo method, string name, bool cardRows)
        {
            var rows = method.GetCustomAttributes<DataAttribute>(inherit: false)
                .SelectMany(data => data.GetData(method).Select(row => (row, (string?)data.Skip))).ToArray();
            if (rows.Length == 0) throw new InvalidOperationException($"No data found for {name}");
            if (!cardRows) return rows;
            return CardFilter.IsReleaseCheck
                ? [.. CardFilter.ForReleaseChecks().Of(rows, row => CardName(row.row))]
                : [.. CardFilter.Current.OfOrFirst(rows, row => CardName(row.row))];
        }
    }
}
