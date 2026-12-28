using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DrawReplacementInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AStolenOrCopiedReplacementFollowsItsControllerAndLeavesWithItsSource(int seats, bool copy)
    {
        using var game = NewGame(seats);
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, Chekov));
        var original = source.Ref;
        var controlled = source;
        if (copy)
        {
            controlled = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones));
            game.Leave(source, ZoneType.Exile);
        }
        else
        {
            source.ChangeController(game.Bob);
        }

        var decisions = Watch(game);
        var draws = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        game.Script(game.Bob).QueueMode(1);
        game.Script(game.Bob).QueueMode(1);
        var effect = new EffectDef.PlayersDraw(new Drawers.Target(0), QuantityDef.Of(2));

        await CastDraw(game, game.Alice, effect, game.Bob);

        Assert.Equal(2, RevealOffers(decisions).Count());
        Assert.All(RevealOffers(decisions), choice => Assert.Same(game.Bob, choice.Decision.For));
        Assert.Equal(2, revealed.Count);
        Assert.Empty(draws);
        Assert.Equal(2, game.Bob.Zones.Hand.Count);

        game.Leave(controlled, ZoneType.Exile);
        await CastDraw(game, game.Alice, effect, game.Bob);

        Assert.Equal(2, RevealOffers(decisions).Count());
        Assert.Equal(new[] { 1, 2 }, draws.Select(draw => draw.Ordinal));

        game.MoveOntoBattlefield(game.Alice, source);
        Assert.NotEqual(original, source.Ref);
        game.Script(game.Alice).QueueMode(1);
        await CastDraw(game, game.Bob, TargetDraw(), game.Alice);

        Assert.Same(game.Alice, RevealOffers(decisions).Last().Decision.For);
        Assert.Single(game.Alice.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    public async Task EachReplacementCanDeclineThenTheNextOneCanApply(int seats, int first)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, Chekov);
        game.Place(game.Alice, "Abundance");
        var dredger = Assert.IsAssignableFrom<Card>(game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard));
        DredgeFactory.Build(dredger, 6, game.Services.Replacements);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(first);
        script.QueueMode(0);
        script.QueueReplacementOrder(1);
        script.QueueYesNo(true);
        var decisions = Watch(game);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(first == 0 ? Chekov : "Abundance", Assert.Single(RevealOffers(decisions)).Decision.Context.SourceName);
        Assert.Same(dredger, Assert.Single(game.Alice.Zones.Hand.CardsView));
        Assert.Empty(reveals);
        Assert.Empty(draws);
        var orders = decisions.Entries.Where(entry => entry.Decision.Context.Reason == DecisionReason.ReplacementOrder);
        Assert.Equal(new[] { 3, 2 }, orders.Select(entry => Assert.IsType<ChooseOption>(entry.Decision).Options.Count));
    }

    [Theory]
    [InlineData(false, 0, false, 1)]
    [InlineData(true, 0, false, 1)]
    [InlineData(false, 4, false, 2)]
    [InlineData(true, 4, false, 2)]
    [InlineData(false, 4, true, 1)]
    [InlineData(true, 4, true, 1)]
    public async Task BothBotsChooseVisibleManaNeedsAndReplaceAnEmptyDraw(bool search, int lands, bool missingColor, int expected)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Grizzly Bears"]));
        var you = game.Alice;
        game.Place(you, Chekov);
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        if (missingColor) game.Place(you, "Divination", ZoneType.Hand);
        var spell = PutDraw(game, you, new EffectDef.Draw(QuantityDef.Of(1)));
        Assert.True(await game.CastAsync(you, spell));
        game.SetAgent(you, search ? BotSeat.Create(you, "Draw fixture", seed: 7) : new HeuristicBotAgent());
        var log = Watch(game);
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        Assert.Equal(expected, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<int>>(Assert.Single(RevealOffers(log)).Answer)));
        Assert.Equal(expected == 1 ? 2 : 1, reveals.Count);
        foreach (var card in you.Zones.Library.CardsView.ToArray())
            game.Place(you, card, ZoneType.Exile);

        await CastDraw(game, you, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(2, RevealOffers(log).Count());
        Assert.NotEqual(0, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<int>>(RevealOffers(log).Last().Answer)));
        Assert.False(you.HasLost);
        Assert.Equal(0, you.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachChildOfADoubledDrawCanUseItsOwnRevealChoice(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Island"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        var doubleDraw = new DrawTwoInstead();
        game.Services.Replacements.Register(doubleDraw);
        game.Place(game.Alice, Chekov);
        var decisions = Watch(game);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(0);
        script.QueueMode(1);
        script.QueueMode(2);

        await CastDraw(game, game.Alice, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Equal(1, doubleDraw.Calls);
        Assert.Equal(2, RevealOffers(decisions).Count());
        Assert.Equal(new[] { "Forest", "Grizzly Bears" }, game.Alice.Zones.Hand.CardsView.Select(card => card.Name));
        Assert.Equal(0, game.Alice.CardsDrawnThisTurn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellsCopyAndOriginalEachOfferFreshDrawChoices(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Grizzly Bears", "Island", "Mountain", "Hill Giant"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
        var you = game.Alice;
        game.Place(you, Chekov);
        await ScenarioKit.Cast(game, you, "Divination", "2U");
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, you, "Twincast", "UU", original);
        foreach (var choice in new[] { 1, 2, 0, 2 }) game.Script(you).QueueMode(choice);
        var decisions = Watch(game);
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        Assert.Equal(4, RevealOffers(decisions).Count());
        Assert.Equal("Island", Assert.Single(draws).Card.Name);
        Assert.Equal(new[] { "Forest", "Grizzly Bears", "Island", "Hill Giant" },
            you.Zones.Hand.CardsView.Select(card => card.Name));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task MissingTheChosenKindRevealsEveryCardAndKeepsNoCard(int size)
    {
        using var game = NewGame(4, size);
        game.Place(game.Alice, Chekov);
        var you = game.Alice;
        var before = you.Zones.Library.CardsView.ToArray();
        var expected = before.ToArray();
        Majik.Core.Random.GameRandomRegistry.Set(you, new Majik.Core.Random.GameRandom(52));
        new Majik.Core.Random.GameRandom(52).Shuffle(expected);
        game.Script(you).QueueMode(2);
        var log = Watch(game);
        var revealed = game.Record<CardRevealedEvent>();

        await CastDraw(game, you, new EffectDef.Draw(QuantityDef.Of(1)));

        Assert.Single(RevealOffers(log));
        Assert.Equal(before, revealed.Select(e => e.Card));
        Assert.Equal(expected, you.Zones.Library.CardsView);
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Equal(0, you.CardsDrawnThisTurn);
    }
}
