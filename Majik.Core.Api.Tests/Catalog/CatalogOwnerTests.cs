using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog.Fixtures;

[Trait("Category", "Guard")]
public sealed class CatalogOwnerTests
{
    private static readonly WholeLineFamily Reader = new OwnerTestReader();

    private sealed class OwnerTestReader() : WholeLineFamily("owner-test", "CR 119.3")
    {
        public OwnerTestReader(int item) : this() => Info = Info with { Item = $"Majik-Gaming/majik#{item}" };

        protected override LineReading? ReadLine(string text, Majik.Core.CardData.CardEntity? card) => null;
        protected override string? PrintLine(LineReading reading) => null;
    }

    [PlaysFamily("owner-test")]
    [CatalogOwner(typeof(OwnerTestReader))]
    private sealed class Game;

    [CatalogOwner(typeof(OwnerTestReader), "row:123456abcdef")]
    private sealed class RowOnly;

    [CatalogOwner(typeof(OwnerTestReader), "row:123456abcdef", "family:owner-test")]
    [CatalogOwner(22, "starts:Equip", "unit:definition")]
    [CatalogOwner(23, "starts:Equip ")]
    private sealed class Both;

    [CatalogOwner(24, "row:123456abcdef")]
    private sealed class Duplicate;

    private static AbilityCatalog.Owners Owners(params Type[] sources) =>
        CatalogOwnerAttribute.Discover([new OwnerTestReader(21)], sources);

    [Fact]
    public void OwnersAreGeneratedWithTheFileAbsentOrPoisoned()
    {
        using var temp = new TempCatalog();
        var expected = Owners(typeof(Game)).Format();
        expected.Should().Be("key\towner\nfamily:owner-test\t#21\n");
        var files = new[] { (AbilityCatalog.OwnersFile, expected) };
        AbilityCatalogGuardTests.StaleFiles(temp.Folder, files).Should().Equal(AbilityCatalog.OwnersFile);
        File.WriteAllText(Path.Combine(temp.Folder, AbilityCatalog.OwnersFile), "key\towner\nfamily:owner-test\t#99\n");
        Owners(typeof(Game)).Format().Should().Be(expected);
        AbilityCatalogGuardTests.StaleFiles(temp.Folder, files).Should().Equal(AbilityCatalog.OwnersFile);
    }

    [Fact]
    public void ExplicitKeysReplaceTheDefaultAndPreservePrecedenceAndSpaces()
    {
        var rowOnly = Owners(typeof(RowOnly));
        rowOnly.OwnerOfFamily("owner-test").Should().BeNull();
        rowOnly.OwnerOf("123456abcdef", "", "owner-test").Should().Be("#21");

        var both = Owners(typeof(Both));
        both.OwnerOf("123456abcdef", "Equip {2}", "owner-test").Should().Be("#21");
        both.OwnerOf("", "Equip {2}", "owner-test").Should().Be("#23");
        both.OwnerOf("", "Equipment", "owner-test").Should().Be("#22");
        both.OwnerOf("", "", "owner-test").Should().Be("#21");
        both.OwnerOf("", "", "unowned-family").Should().BeNull();
        both.DefinitionOwner.Should().Be("#22");
        both.Format().Should().Contain("starts:Equip \t#23\n");
        var stale = () => both.ThrowIfStale([], []);
        stale.Should().Throw<InvalidOperationException>().WithMessage("*row:123456abcdef*unit:definition*");
    }

    [Fact]
    public void DuplicateOwnerKeysNameBothDeclarations()
    {
        var duplicate = () => Owners(typeof(RowOnly), typeof(Duplicate));
        duplicate.Should().Throw<InvalidOperationException>().WithMessage("*row:123456abcdef*Duplicate*RowOnly*");
    }

    [Fact]
    public void AnOwnerRequiresARegisteredReaderWithAPublicItem()
    {
        var unknown = () => CatalogOwnerAttribute.Discover([new EquipFamily()], [typeof(Game)]);
        unknown.Should().Throw<InvalidOperationException>().WithMessage("*Game*OwnerTestReader*registered*");
        var noItem = () => CatalogOwnerAttribute.Discover([Reader], [typeof(Game)]);
        noItem.Should().Throw<InvalidOperationException>().WithMessage("*Game*public*item*");
    }

    [Theory]
    [InlineData(0, "family:one")]
    [InlineData(-1, "family:one")]
    [InlineData(2, "family:")]
    [InlineData(2, "row:no")]
    [InlineData(2, "starts:")]
    [InlineData(2, "starts:Line\tbreak")]
    [InlineData(2, "unit:other")]
    [InlineData(2, "other:x")]
    public void InvalidDeclarationFailsAtItsSource(int issue, string key)
    {
        var owners = new AbilityCatalog.Owners();
        var invalid = () => owners.Add(key, issue, "OwnerFixture");
        invalid.Should().Throw<InvalidOperationException>().WithMessage("*OwnerFixture*");
    }

    private sealed class TempCatalog : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("majik-catalog-").FullName;
        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }
}
