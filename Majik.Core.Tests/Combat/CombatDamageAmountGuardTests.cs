
using System.Runtime.CompilerServices;
using Xunit;

namespace Majik.Core.Tests.Combat;

[Trait("Category", "Guard")]
public sealed class CombatDamageAmountGuardTests
{
    [Fact]
    public void AssignmentAndSearchCandidatesUseTheCombatAmount()
    {
        var assignment = Source("Majik.Core/Combat/CombatDamageAssignment.cs");
        Assert.DoesNotContain(".GetEffectivePower(", assignment, StringComparison.Ordinal);
        Assert.Contains("attacker.CombatDamagePower()", assignment, StringComparison.Ordinal);
        Assert.Contains("b.CombatDamagePower()", assignment, StringComparison.Ordinal);

        foreach (var path in new[] { "Majik.Bot/Combat/CombatSearch.cs", "Majik.Bot/Search/SearchAgent.cs" })
        {
            var source = Source(path);
            Assert.Contains(".Where(c => c.CombatDamagePower() > 0)", source, StringComparison.Ordinal);
            Assert.Contains(".OrderByDescending(c => c.CombatDamagePower()).Take(TopKAttackers)", source, StringComparison.Ordinal);
        }
    }

    private static string Source(string path, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", path));
}
