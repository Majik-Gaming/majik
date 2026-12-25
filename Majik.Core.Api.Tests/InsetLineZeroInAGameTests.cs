using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Line 0 of an adventurer card (CR 716.2b, 716.4, 721.2b, 721.4): the front's characteristics in every zone, the inset's
/// own while it is the spell on the stack. The rows are printed cards; their insets draw a card here, since the
/// faces are what is under test.
/// </summary>
[Trait("NotAGuard", "it compares single built cards; the pool scan behind PrintedStructure is never read")]
public sealed class InsetLineZeroInAGameTests
{
    [Theory]
    [InlineData("Stormshriek Feral // Flush Out")]
    [InlineData("Callous Sell-Sword // Burn Together")]
    // The faces of these rows differ in colour.
    [InlineData("Disruptive Stormbrood // Petty Revenge")]
    [InlineData("Decadent Dragon // Expensive Taste")]
    public async Task EveryZoneShowsTheFront_AndTheStackShowsTheFaceThatWasCast(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var faces = PrintedStructure.ExpectedFaces(row);
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island", "Mountain", "Swamp", "Plains"]), new TestSeat());
        var card = Give(game, row);
        PrintedStructure.Compare(row, card, game.Alice).IsProved.Should().BeTrue(
            string.Join("; ", PrintedStructure.Compare(row, card, game.Alice).Differences));

        foreach (var zone in new[] { ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Battlefield })
        {
            var placed = Give(game, row, zone);
            Shows(placed, faces[0], $"in {zone}");
        }

        using (game.Game.EnterScope())
        {
            var inset = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
                .Single(o => o.Card == card && o.Alternative is AdventureAlternativeCost);
            game.AddMana(game.Alice, Pool(faces[1].ManaCost));
            (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: inset.Alternative)))
                .Should().BeTrue("the inset is cast");
        }

        game.Services.Stack.Top.Should().BeOfType<Spell>();
        Shows(card, faces[1], "on the stack as the inset");
        await game.ResolveAsync();
        Shows(card, faces[0], "after the inset resolves");

        var again = Give(game, row);
        game.AddMana(game.Alice, Pool(faces[0].ManaCost));
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(again, []))).Should().BeTrue("the front is cast");
        Shows(again, faces[0], "on the stack as the front");
    }

    private static Card Give(TestGame game, CardEntity row, ZoneType zone = ZoneType.Hand)
    {
        var printed = row.Print;
        var inset = printed.Faces[1];
        var definition = new CardDefinition(row.Name, Layout.Adventure, Seq.Of(printed.Faces[0],
            new FaceDef(inset.Printed, inset.Abilities, new SpellDef(default, new EffectDef.Draw(QuantityDef.Of(1))))));
        return game.Place(game.Alice, (Card)DefinitionBuild.Build(definition,
            new CardBuildContext(game.Alice, null, game.Services)), zone);
    }

    private static string Pool(string cost) => cost.Replace("{", "").Replace("}", "");

    private static void Shows(Card card, PrintedStructure.FaceChars face, string where)
    {
        var because = $"{face.Name} {where}";
        card.Name.Should().Be(face.Name, because);
        // CR 716.3b, 721.3b: the inset on the stack has no power or toughness; the client's snapshot reads this.
        ((Creature)card).CardPowerAndToughness().HasValue.Should().Be(face.Types.Contains("Creature"), because);
        card.ManaCost.Replace(" ", "").Should().Be(face.ManaCost, because);
        CardColors.GetColors(card).Count().Should().Be(face.Colors.Count, because);
        card.CardTypes.Select(t => t.ToString()).Should().BeEquivalentTo(face.Types, because);
        card.Subtypes.Select(t => t.ToString()).Should().BeEquivalentTo(face.Subtypes, because);
    }
}
