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
/// <para>The slices are not given a collection each: run side by side they
/// keep the thread pool so busy that continuations queued by finished games are
/// not run, and the games they hold piled up to 4 GB. A theory that is as long as
/// its whole CI leg names a few <see cref="Lanes"/> instead: that many
/// collections, each running its slices one after another.</para>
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

    /// <summary>How many collections share out the slices and run side by side. The first is the class's
    /// own, so with one lane (the default) nothing runs beside the class's other tests. A class in a named
    /// collection keeps its one lane: a further lane would run beside the tests it is kept apart from.</summary>
    public int Lanes { get; set; } = 1;
}

public sealed class SlicedTheoryDiscoverer(IMessageSink diagnosticMessageSink) : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo factAttribute)
    {
        var slices = factAttribute.GetNamedArgument<int>(nameof(SlicedTheoryAttribute.Slices));
        if (slices == 0) slices = SlicedTheoryAttribute.DefaultSlices;
        var cardRows = factAttribute.GetNamedArgument<bool>(nameof(SlicedTheoryAttribute.CardRows));
        var lanes = factAttribute.GetNamedArgument<int>(nameof(SlicedTheoryAttribute.Lanes));
        // One instance for each lane: xunit tells collections apart by the id each instance is given.
        var methods = Enumerable.Range(0, Math.Max(lanes, 1))
            .Select(lane => lane == 0 ? testMethod : InLane(testMethod, lane, lanes)).ToArray();
        return Enumerable.Range(0, slices).Select(slice => (IXunitTestCase)new SlicedRowsTestCase(
            diagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(), methods[slice % methods.Length], slice, slices, cardRows)).ToList();
    }

    private static ITestMethod InLane(ITestMethod method, int lane, int lanes)
    {
        var own = method.TestClass.TestCollection;
        if (own.CollectionDefinition is not null || method.TestClass.Class.GetCustomAttributes(typeof(CollectionAttribute)).Any())
            throw new InvalidOperationException($"{method.TestClass.Class.Name} is in a named collection: its theory cannot have lanes.");
        var collection = new TestCollection(own.TestAssembly, null, $"{own.DisplayName} (lane {lane + 1} of {lanes})");
        return new TestMethod(new TestClass(collection, method.TestClass.Class), method.Method);
    }
}
