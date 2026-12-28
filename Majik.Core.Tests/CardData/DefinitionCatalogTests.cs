using System.Collections.Frozen;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class DefinitionCatalogTests
{
    private const string First = "Tarmogoyf";
    private const string Second = "Expansion // Explosion";
    private const string Resource = "catalog-test.definitions.pack";

    [Fact]
    public void ADeclaredNameMissingFromThePackFailsBeforeEitherSourceIsServed()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            NamedCardFactory.WithPack(Pack(Compiled(Second)), Moved(First, Second)));
        Assert.Contains(First, error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Fact]
    public void CompiledAndPackedDeclarationsCannotBothClaimAName()
    {
        var error = Assert.Throws<InvalidOperationException>(() => NamedCardFactory.WithPack(Pack(Compiled(First))));
        Assert.Contains("compiled class", error.Message);
        Assert.Contains(First, error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Theory]
    [InlineData("Walking Ballista", "compiled class")]
    [InlineData("Assaultron Invader", "alias")]
    [InlineData("Wastes", "inline fallback")]
    public void OtherCompiledRegistrationsAlsoReserveNames(string name, string origin)
    {
        var error = Assert.Throws<InvalidOperationException>(() => NamedCardFactory.WithPack(Pack(Card(name, "NewKey"))));
        Assert.Contains(name, error.Message);
        Assert.Contains(origin, error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Fact]
    public void LegacyJsonRegistrationsAlsoReserveNames()
    {
        var name = NamedCardFactory.GeneratedJsonCardNames.First(name => !ImplementedCardNames.InlineFallbackNames.Contains(name));
        var error = Assert.Throws<InvalidOperationException>(() => NamedCardFactory.WithPack(Pack(Card(name, "NewKey"))));
        Assert.Contains(name, error.Message);
        Assert.Contains("legacy JSON", error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Fact]
    public void ClassKeyCollisionsIgnoreCase()
    {
        const string other = "Second Card";
        var error = Assert.Throws<InvalidOperationException>(() =>
            NamedCardFactory.WithPack(Pack(Card(other, Compiled(First).ClassKey.ToLowerInvariant()))));
        Assert.Contains(First, error.Message);
        Assert.Contains(other, error.Message);
        Assert.Contains("Class key", error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Fact]
    public void BrokenTextCannotFallThroughToACompiledDefinition()
    {
        var input = Compiled(First);
        var bytes = DefinitionPackWriter.Write([input]);
        bytes[^1] = (byte)'!';
        var catalog = NamedCardFactory.WithPack(DefinitionPack.Open(bytes, Resource), Moved(First));

        var first = Assert.Throws<FormatException>(() => catalog.Find(First));
        Assert.Same(first, Assert.Throws<FormatException>(() => catalog.Find(First)));
        Assert.Contains(First, first.Message);
        Assert.Contains(Resource, first.Message);
        Assert.Contains("byte ", first.Message);
    }

    // The generator writes a card anew while its old text still names a record that was renamed (#7375).
    [Fact]
    public void WhetherACardIsTheRegisteredOne_IsAnsweredWithoutReadingItsText()
    {
        var fresh = NamedCardFactory.CompiledDeclaration(First)!;
        var bytes = DefinitionPackWriter.Write([Compiled(First)]);
        bytes[^1] = (byte)'!';
        var broken = NamedCardFactory.WithPack(DefinitionPack.Open(bytes, Resource), Moved(First));
        Assert.False(broken.IsRegistered(fresh));
        Assert.Throws<FormatException>(() => broken.Find(First));
        Assert.False(broken.IsRegistered(fresh));

        var good = NamedCardFactory.WithPack(Pack(Compiled(First)), Moved(First));
        Assert.True(good.IsRegistered(good.Find(First)!));
        Assert.False(good.IsRegistered(fresh));
        Assert.True(NamedCardFactory.IsDeclared(NamedCardFactory.DeclaredDefinitionOf(First)!));
        Assert.False(NamedCardFactory.IsDeclared(good.Find(First)!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogPublishesOneDefinitionPerNameBesideSeedInitialization(bool twoNames)
    {
        var catalog = twoNames
            ? NamedCardFactory.WithPack(Pack(Compiled(First), Compiled(Second)), Moved(First, Second))
            : NamedCardFactory.WithPack(Pack(Compiled(First)), Moved(First));
        using var gate = new Barrier(32);
        var readers = Enumerable.Range(0, 32).Select(i => Task.Factory.StartNew(() =>
        {
            gate.SignalAndWait();
            if (i == 0)
                Assert.NotNull(EmbeddedCardRepository.Shared.GetByName(First));
            if (twoNames && i % 2 != 0)
                _ = catalog.Find(Second);
            return (First: catalog.Find(First), Second: catalog.Find(Second));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var results = await Task.WhenAll(readers).WaitAsync(HangGuard.Bound);
        Assert.NotNull(results[0].First);
        Assert.NotNull(results[0].Second);
        Assert.All(results, result =>
        {
            Assert.Same(results[0].First, result.First);
            Assert.Same(results[0].Second, result.Second);
        });
        Assert.NotSame(NamedCardFactory.CompiledDeclaration(First), results[0].First);
        Assert.Equal(NamedCardFactory.CompiledDeclaration(First), results[0].First);
        Assert.Equal(twoNames, !ReferenceEquals(NamedCardFactory.CompiledDeclaration(Second), results[0].Second));
        Assert.Null(catalog.Find("No Such Majik Test Card"));
        Assert.Single(catalog.DefinitionNames, name => name == First);
        Assert.Single(catalog.ContextNames, name => name == First);

        var same = true;
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 10_000; i++)
                same &= ReferenceEquals(results[0].First, catalog.Find(First));
        }).AtMost(0);
        Assert.True(same);
    }

    [Fact]
    public void RepositoryKeepsAliasesAndFaceNames()
    {
        var repository = EmbeddedCardRepository.Shared;
        Assert.Same(repository.GetByName("Walking Ballista"), repository.GetByName("Assaultron Invader"));
        Assert.Equal("Walking Ballista", repository.GetByName("Assaultron Invader")!.Name);
        const string fable = "Fable of the Mirror-Breaker // Reflection of Kiki-Jiki";
        Assert.Same(repository.GetByName(fable), repository.GetByName("Fable of the Mirror-Breaker"));
        Assert.Equal("Reflection of Kiki-Jiki", repository.GetByName(fable)!.Faces[1].Name);
        Assert.Same(repository.GetByName("Island"), repository.GetByName("Island // Island")!.CanonicalRow);
    }

    [Fact]
    public void AResourceAbsentFromTheManifestNamesTheCatalogAndResource()
    {
        var error = Assert.Throws<FormatException>(() => DefinitionPack.OpenResource(typeof(DefinitionCatalogTests).Assembly, Resource));
        Assert.Contains("Definition catalog", error.Message);
        Assert.Contains(Resource, error.Message);
    }

    [Fact]
    public void TheProcessCatalogCannotBeReplacedAfterFirstUse()
    {
        _ = NamedCardFactory.DeclaredDefinitionOf(First);
        Assert.Throws<InvalidOperationException>(() => NamedCardFactory.UseTestCatalog(
            NamedCardFactory.WithPack(Pack())));
    }

    private static FrozenSet<string> Moved(params string[] names) => names.ToFrozenSet(StringComparer.Ordinal);
    private static DefinitionPack Pack(params DefinitionPackWriter.Input[] cards) =>
        DefinitionPack.Open(DefinitionPackWriter.Write(cards), Resource);

    private static DefinitionPackWriter.Input Compiled(string name)
    {
        var card = GeneratedCardInventory.CompiledGenerated().Single(row => row.Name == name);
        return new(card.ClassKey, name, DefinitionText.Write(card.ClassKey, NamedCardFactory.CompiledDeclaration(name)!));
    }

    private static DefinitionPackWriter.Input Card(string name, string key) =>
        new(key, name, DefinitionText.Write(key, CardDefinition.Creature(name, "{G}", 1, 2)));
}
