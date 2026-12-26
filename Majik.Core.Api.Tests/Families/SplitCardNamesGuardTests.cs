using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Game;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary><c>ObjectNames.DistinctCount</c> takes the objects with two names in any order (CR 201.2b). That is right only
/// while no name of a split card is on another card.</summary>
[Trait("Category", "Guard")]
public sealed class SplitCardNamesGuardTests
{
    [Fact]
    public void NoNameOfASplitCardIsOnAnotherCard()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var split = pool.Where(card => card.Layout == "split").Select(card => card.Name).Distinct()
            .SelectMany(name => name.Split(" // ")).ToList();
        Assert.NotEmpty(split);
        Assert.Empty(split.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key));
        Assert.Empty(split.Intersect(pool.Select(card => card.Name)));
    }

    [Fact]
    public void EverySplitSpellPairHasItsPrintedFacesAndRoomsHaveNoSpellSpec()
    {
        var split = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "split").ToArray();
        var expected = split.Where(row => row.Faces.All(IsSpell)).ToArray();
        Assert.Equal(expected.Select(row => row.Name).Order(), SplitCards.All.Select(spec => spec.Name).Order());

        foreach (var row in split)
        {
            var spec = SplitCards.Named(row.Name);
            if (!row.Faces.All(IsSpell))
            {
                Assert.All(row.Faces, face => Assert.Contains("Room", face.TypeLine));
                Assert.Null(spec);
                Assert.Null(SplitCards.For(DeckCardShellBuilder.Build(row)));
                continue;
            }

            Assert.NotNull(spec);
            Assert.Equal((row.Faces[0].Name, row.Faces[0].ManaCost, row.Faces[0].TypeLine == "Sorcery"),
                (spec.Left.Name, spec.Left.ManaCost, spec.Left.IsSorcery));
            Assert.Equal((row.Faces[1].Name, row.Faces[1].ManaCost, row.Faces[1].TypeLine == "Sorcery"),
                (spec.Right.Name, spec.Right.ManaCost, spec.Right.IsSorcery));
            Assert.Equal(row.Cmc, spec.FusedCost.TotalValue);
            Assert.Equal(row.ScryfallKeywords.Contains("Fuse"), spec.Fuse);
            Assert.Equal(row.ScryfallKeywords.Contains("Aftermath"), spec.Aftermath);
            if (row.IsImplemented) Assert.True(CastFaces.HasSplitCastRoute(spec), row.Name);
            if (spec.Aftermath) Assert.False(CastFaces.HasSplitCastRoute(spec), row.Name);
        }

        static bool IsSpell(CardEntityFace face) => face.TypeLine is "Instant" or "Sorcery";
    }

    [Fact]
    public void AmbiguousLeftNameFailsWithBothPrintings()
    {
        static CardEntity Pair(string right) => new()
        {
            Layout = "split",
            Name = $"Left // {right}",
            Faces = [new("Left", "{R}", "Instant"), new(right, "{U}", "Instant")],
        };

        var error = Assert.Throws<InvalidOperationException>(() => SplitCards.BuildIndex([Pair("One"), Pair("Two")]));
        Assert.Contains("Ambiguous split card name 'Left'", error.Message);
        Assert.Contains("Left // One", error.Message);
        Assert.Contains("Left // Two", error.Message);
    }
}
