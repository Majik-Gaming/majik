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
        var cardRows = factAttribute.GetNamedArgument<bool>(nameof(SlicedTheoryAttribute.CardRows));
        return Enumerable.Range(0, slices).Select(slice => (IXunitTestCase)new SlicedRowsTestCase(
            diagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod, slice, slices, cardRows));
    }
}
