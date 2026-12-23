using Majik.Core.Api.Tests.Families;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// Not a check: writes the family claims (they are found in this assembly) to the file named by
/// <c>MAJIK_CLAIMS_OUT</c>, for <c>replace-factories --claims</c>. It does nothing without the variable.
/// </summary>
[Trait("NotAGuard", "writes a file for a tool when asked to")]
public sealed class ReplaceFactoriesClaimsTests
{
    [Fact]
    public void WriteTheClaimsWhenAskedTo()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_CLAIMS_OUT") is not { Length: > 0 } path) return;

        File.WriteAllLines(path, FamilyRegistry.Claims()
            .Select(c => $"{c.Item1.Card}\t{c.Item1.Line}\t{c.Citation}")
            .Order(StringComparer.Ordinal));
    }
}
