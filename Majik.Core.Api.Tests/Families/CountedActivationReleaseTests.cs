using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Strict admission and whole-card games at two and four seats, including an omitted operation")]
[Trait("NotAGuard", "Targeted whole-card games at two and four seats for the released printings")]
public sealed class CountedActivationReleaseTests
{
    [Theory]
    [InlineData("Sanctum of Tranquil Light")]
    [InlineData("Tamiyo's Logbook")]
    [InlineData("Waterbending Scroll")]
    public async Task EachPrintingPlaysWholeAndTheGameRejectsAnOmittedOperation(string name)
    {
        var repo = EmbeddedCardRepository.Shared;
        Assert.Empty(CardPlayability.RefusedIn([name], repo, seats: 2));
        Assert.Empty(CardPlayability.RefusedIn([name], repo, seats: 4));
        using (var game = Table.New(Variant.Plain))
        {
            Assert.Equal(2, game.Players.Count);
            var card = repo.GetByName(name)!;
            var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, card.ManaCost!);
            Assert.True(await game.CastAsync(game.Alice, source));
            await game.ResolveAsync();
            var printed = Assert.Single(PrintedLines.Of(card), line => line.Number > 0);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
            Assert.Equal(printed.Text, ability.Label);
            Assert.Null(ability.ActivatedFrom);
            Assert.Equal(ZoneType.Battlefield, source.Zone);
            var run = new SimpleActivationGame(game, game.Alice, source, printed.Text);
            run.Arrange();
            Assert.True(await run.ActivateAsync(ability));
            run.CheckPaid();
            await game.ResolveAsync();
            run.Check();
        }
        await WholeCards.WholeCards.PlayAtFourSeats(name);

        using var omit = DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != name) return definition;
            var face = Assert.Single(definition.Faces);
            Assert.IsType<ActivatedAbilityDef>(Assert.Single(face.Abilities));
            return new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, default, face.Spell)),
                definition.DefinitionKey);
        });
        var failure = await Assert.ThrowsAsync<WholeCardFailure>(() => WholeCards.WholeCards.Play(name));
        Assert.Contains("has the ability its line prints", failure.Message, StringComparison.Ordinal);
    }
}
