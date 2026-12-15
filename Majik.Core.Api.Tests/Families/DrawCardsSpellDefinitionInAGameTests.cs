using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5990 — "Draw N cards." as a generated spell ability (CR 113.3a, 121.1, 608.2c). The two pool standalones that the
/// family wrote a definition for are cast by name in real games: the spell that resolves is the definition's, no template
/// or factory is on its path, the caster draws one card at a time and nobody else does, a short library and the dredge
/// replacement (CR 121.2, 121.4, 121.6a, 702.52) are those of the shared draw path. Their line is still proved by the
/// per-card games of <see cref="DrawCardsLinesInAGameTests"/>: the family's scenario proof is #5969.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DrawCardsSpellDefinitionInAGameTests
{
    public static TheoryData<string, int> Standalones => new()
    {
        { "Brilliant Plan", 3 },
        { "Touch of Brilliance", 2 },
    };

    private static string[] Islands(int count) => Enumerable.Repeat("Island", count).ToArray();

    private static TestGame NewGame(int aliceCards) => new(alice: new(Deck: Islands(aliceCards)),
        bob: new(Deck: Islands(12)), carol: new(Deck: Islands(12)));

    private static async Task<Card> Cast(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = SpellLines.InHandWithItsMana(game, row);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public void TheStandalone_IsABuiltDefinition_WhoseSpellIsTheTargetlessFixedDraw(string name, int count)
    {
        using var game = NewGame(12);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        var definition = card.Definition;

        definition.Should().NotBeNull($"{name} is a definition card");
        definition!.Faces[0].Abilities.Should().BeEmpty();
        definition.Faces[0].Spell.Should().Be(new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(count))));
        NamedCardFactory.DefinitionOf(name).Should().Be(definition);
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public void NoTemplateOrFactory_IsOnTheStandalonesPath_TheLookupByNameRefusesIt(string name, int count)
    {
        count.Should().BeGreaterThan(0);
        using var game = NewGame(12);
        var factory = new ScryfallCardFactory(EmbeddedCardRepository.Shared);

        var lookup = () => factory.LookupSpellDefinitionWithSource(name, game.Alice, _ => null!);

        lookup.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("definition card").And.Contain(name);
        EmbeddedCardRepository.HasFactory(name).Should().BeTrue("the generated definition is registered under its name");
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public async Task TheStandalone_DrawsItsCountOneAtATimeFromTheTop_AndNobodyElseDoes(string name, int count)
    {
        using var game = NewGame(12);
        var top = game.Alice.Zones.Library.CardsView.Take(count).ToList();
        var drawn = game.Record<CardDrawnEvent>();

        var card = await Cast(game, name);
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty("nothing is drawn as the spell is cast");
        await game.ResolveAsync();

        drawn.Select(d => (d.Player, d.Card)).Should().Equal(top.Select(c => (game.Alice, c)));
        game.Alice.Zones.Hand.CardsView.Should().Equal(top);
        game.Alice.Zones.Library.Count.Should().Be(12 - count);
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.CardsView.Should().BeEmpty();
        game.Carol.Zones.Hand.CardsView.Should().BeEmpty();
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 20, 20));
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public async Task ALibraryWithTheLastCardsOnly_IsDrawnSafely_AndOneShortLosesAtTheNextCheck(string name, int count)
    {
        using (var exact = NewGame(count))
        {
            await Cast(exact, name);
            await exact.ResolveAsync();
            exact.Alice.Zones.Hand.Count.Should().Be(count);
            exact.CheckStateBasedActions();
            exact.Alice.HasLost.Should().BeFalse("drawing the last card is not drawing from an empty library (CR 121.4)");
        }

        foreach (var cards in new[] { count - 1, 0 })
        {
            using var game = NewGame(cards);
            var drawn = game.Record<CardDrawnEvent>();

            await Cast(game, name);
            await game.ResolveAsync();

            drawn.Should().HaveCount(cards, "only the cards that are there are drawn, the rest attempted all the same (CR 121.6a)");
            game.CheckStateBasedActions();
            game.Alice.HasLost.Should().BeTrue($"{name} drew from an empty library (CR 704.5b)");
            game.Bob.HasLost.Should().BeFalse();
            game.Carol.HasLost.Should().BeFalse();
        }
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public async Task AcceptedDredge_ReplacesTheFirstDraw_AndTheRestAreDrawnInOrder(string name, int count)
    {
        using var game = NewGame(12);
        var top = game.Alice.Zones.Library.CardsView.ToArray();
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await Cast(game, name);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().Equal(new[] { imp }.Concat(top.Skip(5).Take(count - 1)),
            "dredge 5 mills five and returns the Imp in place of the first draw (CR 702.52a), then the remaining draws follow");
        drawn.Select(d => d.Card).Should().Equal(top.Skip(5).Take(count - 1), "the replaced draw publishes no draw");
        game.Alice.Zones.Library.CardsView.Should().Equal(top.Skip(5 + count - 1));
        game.Bob.Zones.Hand.CardsView.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Standalones))]
    public async Task DeclinedDredge_DrawsEveryCard_AndTheImpStaysInTheGraveyard(string name, int count)
    {
        using var game = NewGame(12);
        var top = game.Alice.Zones.Library.CardsView.Take(count).ToList();
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        // The offer is made again for each draw that could be replaced (CR 121.6a): one answer for each of them.
        for (var draw = 0; draw < count; draw++) game.Script(game.Alice).QueueYesNo(false);

        await Cast(game, name);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.CardsView.Should().Equal(top);
        imp.Zone.Should().Be(ZoneType.Graveyard);
    }
}
