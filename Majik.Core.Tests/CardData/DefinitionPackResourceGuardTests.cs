using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class DefinitionPackResourceGuardTests
{
    [Fact]
    public void CardProofResourcesMatchTheSourceFiles()
    {
        const string prefix = "Majik.Core.CardData.";
        var data = Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "CardData");
        var resources = Directory.EnumerateFiles(Path.Combine(data, "Records"), "*.tsv")
            .Select(path => prefix + "Records." + Path.GetFileName(path))
            .ToList();
        resources.Should().NotBeEmpty();
        resources.AddRange([
            prefix + "uncalled-overload-losses.tsv",
            prefix + "three-seat-proofs.tsv",
            prefix + "unresolved-mana-lines.tsv",
            prefix + "definitions.pack",
        ]);

        CardDataResources.Assembly.GetManifestResourceNames().Should().BeEquivalentTo(resources);
        typeof(CardRecords).Assembly.GetManifestResourceNames().Should().NotIntersectWith(resources);
    }
}
