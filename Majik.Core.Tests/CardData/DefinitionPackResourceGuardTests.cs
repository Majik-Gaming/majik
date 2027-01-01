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

        var embedded = CardDataResources.Assembly.GetManifestResourceNames();
        // Never BeEquivalentTo: it pairs every name with every other, minutes for this many.
        embedded.Except(resources).Should().BeEmpty("each embedded resource is a source file");
        resources.Except(embedded).Should().BeEmpty("each source file is embedded");
        embedded.Order(StringComparer.Ordinal).Should().Equal(resources.Order(StringComparer.Ordinal));
        typeof(CardRecords).Assembly.GetManifestResourceNames().Should().NotIntersectWith(resources);
    }
}
