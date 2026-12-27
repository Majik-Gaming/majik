using Majik.Core.Abilities;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 400.7j, 701.6a. The object a counter exiled is the whole card, whichever face was the spell.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CounterExileFacesInAGameTests
{
    [Fact]
    public async Task ABackFaceSpellNamesItsDoubleFacedCard()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        card.MdfcState = new MdfcState(card.Name, "Test Bear", MdfcFace.Spell("Test Bear", "{R}", [CardType.Creature],
            _ => new Creature("Test Bear", "{R}", 2, 2, subtypes: [CardSubtype.Bear]), (_, _, _, _) => CastDefinitions.PlainPermanent));
        game.AddMana(game.Bob, "R");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], MdfcBackFace: true)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.NotSame(card, spell.Card);

        await ExilesTheCard(game, spell, card);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ACounteredAdventureIsExiledWithoutItsPermission(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(game.Bob, "1R");
        var way = Assert.Single(Offers(game, card), option => option.Label.Contains("Stomp"));
        game.Script(game.Bob).QueueTargets([game.Alice]);
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative)));

        await ExilesTheCard(game, Assert.IsType<Spell>(game.Services.Stack.Top), card);

        // CR 715.3d. Only an Adventure spell that resolves lets its controller cast the card from exile.
        game.AddMana(game.Bob, "2RR");
        Assert.Empty(Offers(game, card));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AFaceDownSpellIsRevealedAndExiledFaceUp(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Mind Stone", ZoneType.Hand));
        var morph = game.Place(game.Bob, "Canyon Lurkers", ZoneType.Exile).Abilities.OfType<FaceDownCastAbility>().Single();
        card.AddAbility(morph.Definition.CreateAbility(card, game.Bob));
        game.AddMana(game.Bob, "3");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: FaceDownCastCost.Of(card))));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(card.IsFaceDown);
        var moves = game.Record<CardMovedEvent>();

        // CR 708.4. The spell is a creature spell, though the card is an artifact.
        await ScenarioKit.Cast(game, game.Alice, "Deny Existence", "2U", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.False(card.IsFaceDown);
        Assert.False(card.IsExiledFaceDown);
        Assert.NotNull(Assert.Single(moves, move => ReferenceEquals(move.Card, card)).FaceDownReveal);
    }

    private static CastOption[] Offers(TestGame game, Card card)
    {
        using var scope = game.Game.EnterScope();
        return CastOptions.Candidates(game.Bob, game.Context(game.Bob)).Where(option => option.Card == card).ToArray();
    }

    private static async Task ExilesTheCard(TestGame game, Spell spell, Card card)
    {
        using var scope = game.Game.EnterScope();
        var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), [[spell]]);
        var result = await new EffectDef.CounterSpell(0, ZoneType.Exile).ResolveCounter(new EffectContext(context, null));

        Assert.True(result.WasCountered);
        Assert.Equal(card.Ref, result.ExiledObject);
        Assert.Same(card, game.Game.TryGet(card.Ref));
        Assert.Same(card, Assert.Single(game.Bob.Zones.Exile.GetCards()));
    }
}
