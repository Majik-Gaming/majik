using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The generator emits distinct frames for three land families")]
public sealed class LandDefinitionFormsInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Azorius Chancery", "land-enters-return-a-land", typeof(TriggeredAbilityDef))]
    [InlineData("Flooded Strand", "fetch-land", typeof(ActivatedAbilityDef))]
    [InlineData("Hallowed Fountain", "pay-life-or-enters-tapped", typeof(PayLifeOrEntersTappedDef))]
    public void Generator_WritesTheSharedForm(string name, string family, Type form)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(row, typeof(LandDefinitionFormsInAGameTests));
        generated.Card.Should().NotBeNull(string.Join(", ", generated.Refusals));
        var ability = generated.Card!.Lines.Single(line => line.Reading.Family == family).Abilities.Single();
        ability.GetType().Should().BeAssignableTo(form);
        DefinitionSource.Write(generated.Card).Should().NotBeEmpty();
    }

    [Fact]
    public async Task TheReadersCarryDifferentLifeAmountsIntoTheGame()
    {
        var fetchRow = new CardEntity
        {
            Name = "Flooded Strand", TypeLine = "Land", Layout = "normal",
            OracleText = "{T}, Pay 4 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.",
        };
        var entryRow = new CardEntity
        {
            Name = "Hallowed Fountain", TypeLine = "Land — Plains Island", Layout = "normal",
            OracleText = "As this land enters, you may pay 3 life. If you don't, it enters tapped.",
        };
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var row in new[] { fetchRow, entryRow })
        {
            var generated = DefinitionGenerator.Generate(row);
            generated.Card.Should().NotBeNull(string.Join(", ", generated.Refusals));
            DefinitionSource.Write(generated.Card!).Should().NotBeEmpty();
            definitions[row.Name] = generated.Card!.Definition;
        }
        using var game = new TestGame(alice: new(Deck: [entryRow.Name]), definitions: definitions);
        var fetch = game.Place(game.Alice, fetchRow.Name);
        var paid = game.Record<LifePaidEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, fetch.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(16);
        await game.ResolveAsync();

        paid.Select(e => e.Amount).Should().Equal([4, 3]);
        game.Alice.LifeTotal.Should().Be(13);
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().ContainSingle()
            .Which.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FloodedStrand_ShufflesWhenNoCardIsFound(bool canFindLand)
    {
        using var game = new TestGame(alice: new(Deck: canFindLand
            ? ["Island", "Swamp", "Forest"] : ["Mountain", "Swamp", "Forest"]));
        var land = game.Place(game.Alice, "Flooded Strand");
        var ability = land.Abilities.OfType<IActivatedAbility>().Single();
        var shuffled = game.Record<LibraryShuffledEvent>();
        if (canFindLand) game.Script(game.Alice).QueueLibraryPick(_ => null);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(19);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(3);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        var shuffle = shuffled.Should().ContainSingle(
            "Rules 701.23b and 701.24a require the shuffle even when the search finds nothing").Which;
        shuffle.Player.Should().Be(game.Alice);
        shuffle.Reason.Should().Be("fetch-land");
    }
}
