using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Majik.TestSupport;

/// <summary>A theory whose first argument in each row is the card name. The regular
/// xUnit theory runs in CI. The release command runs only matching rows.</summary>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Majik.TestSupport.ReleaseCardTheoryDiscoverer", "Majik.TestSupport")]
public sealed class ReleaseCardTheoryAttribute : TheoryAttribute;

public sealed class ReleaseCardTheoryDiscoverer(IMessageSink sink) : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(
        ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo attribute)
    {
        if (!CardFilter.IsReleaseCheck || !string.IsNullOrEmpty(attribute.GetNamedArgument<string>(nameof(FactAttribute.Skip))))
            return new TheoryDiscoverer(sink).Discover(options, method, attribute);

        return [new SlicedRowsTestCase(sink, options.MethodDisplayOrDefault(),
            options.MethodDisplayOptionsOrDefault(), method, 0, 1, cardRows: true)];
    }
}
