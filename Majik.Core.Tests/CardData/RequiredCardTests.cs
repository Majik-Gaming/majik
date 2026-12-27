using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class RequiredCardTests
{
    [Fact]
    public void UnknownNameFailsInBothLookups()
    {
        const string missing = "Zz Unregistered Definition";
        using var game = new TestGame();

        Assert.Contains(missing, Assert.Throws<InvalidOperationException>(() => RequiredCard.Definition(missing)).Message);
        Assert.Contains(missing, Assert.Throws<InvalidOperationException>(() => RequiredCard.Build<ICard>(missing, game.Alice)).Message);
    }

    [Fact]
    public void ANameWithoutItsOwnDefinitionFails_InsteadOfBuildingAnotherCard()
    {
        using var game = new TestGame();
        var handWritten = ImplementedCardNames.FactoryBackedNames.Order(StringComparer.Ordinal)
            .First(name => NamedCardFactory.DeclaredDefinitionOf(name) is null);

        // A card with its own factory, one face of a two-faced card, a reprint alias and a wrong case.
        foreach (var name in new[] { handWritten, "Brightcap Badger", "Assaultron Invader", "mutavault" })
            Assert.Contains($"'{name}'", Assert.Throws<InvalidOperationException>(
                () => RequiredCard.Build<ICard>(name, game.Alice)).Message);
    }

    [Fact]
    public void RequiredTypeMustMatchTheBuiltCard()
    {
        const string name = "Mutavault";

        using var game = new TestGame();
        var error = Assert.Throws<InvalidOperationException>(() => RequiredCard.Build<Creature>(name, game.Alice));

        Assert.Contains(name, error.Message);
        Assert.Contains(nameof(Creature), error.Message);
        Assert.Contains(nameof(Land), error.Message);
    }

    [Fact]
    public void ACombinedPrintedNameBuildsIndependentCardsWithBothFaces()
    {
        const string name = "Brightcap Badger // Fungus Frolic";
        using var game = new TestGame();

        var definition = RequiredCard.Definition(name);
        var first = RequiredCard.Build<Creature>(name, game.Alice);
        var second = RequiredCard.Build<Creature>(name, game.Bob);

        Assert.Equal(new[] { "Brightcap Badger", "Fungus Frolic" }, definition.Faces.Select(face => face.Printed.Name));
        Assert.Equal("Brightcap Badger", first.Name);
        Assert.Same(game.Alice, first.Owner);
        Assert.Same(game.Bob, second.Owner);
        Assert.NotSame(first, second);
    }
}
