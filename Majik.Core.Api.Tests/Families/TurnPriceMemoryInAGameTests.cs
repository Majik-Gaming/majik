using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.76a, 702.117a, 702.173a. What this turn has to hold for a price to be open.</summary>
public sealed class TurnPriceMemoryInAGameTests
{
    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static PriorityAction.CastSpell? Offer(TestGame game, ICard card) =>
        OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects).OfType<PriorityAction.CastSpell>()
            .SingleOrDefault(cast => ReferenceEquals(cast.Card, card)
                && cast.AlternativeCost is PrintedAlternativeCost price && TurnCastPrice.Of(price.Spec.Keyword) is not null);

    private static int Hit(TestGame game, object recipient, Permanent source) =>
        DamageFunnel.Deal(recipient, 1, source, combat: true, events: game.Services.EventBus);

    [Theory]
    [InlineData("as it is", true)]
    [InlineData("loses its types", false)]
    [InlineData("loses its types afterwards", true)]
    [InlineData("an opponent's", false)]
    [InlineData("taken from an opponent", true)]
    [InlineData("taken by an opponent afterwards", true)]
    [InlineData("hits a planeswalker", false)]
    [InlineData("hits its own controller", true)]
    public async Task TheSourceCountsAsItWasWhenItDealtTheDamage(string how, bool open)
    {
        // CR 702.76a. "A player" is any player, and never a planeswalker.
        using var game = NewGame(4);
        var you = game.Alice;
        var card = game.Place(you, "Thieves' Fortune", ZoneType.Hand);
        game.AddMana(you, "U");
        var source = how == "taken from an opponent" ? ControlledNotOwned.Put(game, game.Bob, you, "Woodland Changeling")
            : (Permanent)game.Place(how == "an opponent's" ? game.Bob : you, "Woodland Changeling");
        async Task LoseTypes()
        {
            await ScenarioKit.Cast(game, game.Bob, "Lignify", "1G", source);
            await game.ResolveAsync();
        }
        game.SetTurn(game.Bob);
        if (how == "loses its types") await LoseTypes();

        Assert.Equal(1, Hit(game, how switch
        {
            "hits a planeswalker" => game.Place(game.Players[3], "Liliana of the Veil"),
            "hits its own controller" => you,
            _ => game.Players[3],
        }, source));

        if (how == "loses its types afterwards") await LoseTypes();
        if (how == "taken by an opponent afterwards") game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        Assert.Equal(open, Offer(game, card) is not null);
        if (Offer(game, card) is { } offer) Assert.True(await game.ActAsync(you, offer));
    }

    [Fact]
    public void DamageGivenAsPoisonOpensIt_AndUndoingTheFirstHitKeepsTheSecond()
    {
        // CR 120.3b.
        using var game = NewGame();
        var card = game.Place(game.Alice, "Thieves' Fortune", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var changeling = (Permanent)game.Place(game.Alice, "Woodland Changeling");
        changeling.AddAbility(new Majik.Core.Abilities.KeywordAbility("Infect", changeling, game.Alice));
        Hit(game, game.Bob, bears);
        Hit(game, game.Bob, changeling);
        Assert.Equal(1, game.Bob.PoisonCounters);
        Assert.NotNull(Offer(game, card));

        game.Services.TurnState.ReverseDamage(0, 1);
        Assert.NotNull(Offer(game, card));
        game.Services.TurnState.ReverseDamage(0, 1);
        Assert.Null(Offer(game, card));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EscapeDetectionReturnsABlueCreatureAndPaysOnlyWhatIsAdded(bool taxed)
    {
        // CR 118.9d, 608.2b, 702.173a. The creature that pays may be the target: then nothing is drawn.
        using var game = NewGame();
        var you = game.Alice;
        if (taxed) game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var card = game.Place(you, "Escape Detection", ZoneType.Hand);
        var assassin = (Permanent)game.Place(you, "Royal Assassin");
        var blue = (Permanent)game.Place(you, "Storm Crow");
        Hit(game, game.Bob, assassin);
        if (taxed)
        {
            Assert.Null(Offer(game, card));
            game.AddMana(you, "1");
        }
        game.Script(you).QueueTargets([blue]);

        Assert.True(await game.ActAsync(you, Offer(game, card)!), string.Join(" ", game.Script(you).ActionsReversed));

        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Hand, blue.Zone);
        Assert.Equal(ZoneType.Battlefield, assassin.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Same(blue, Assert.Single(you.Zones.Hand.CardsView));
    }

    [Theory]
    [InlineData("nothing", false)]
    [InlineData("a land", false)]
    [InlineData("a countered spell", true)]
    [InlineData("an opponent's spell", false)]
    public async Task SurgeAsksForAnotherSpellThatWasCast(string what, bool open)
    {
        // CR 702.117a. Ruling of 2016-01-22: a countered spell counts.
        using var game = NewGame(4);
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Comparative Analysis", ZoneType.Hand);
        switch (what)
        {
            case "a land":
                Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, "Forest", ZoneType.Hand))));
                break;
            case "a countered spell":
                await ScenarioKit.Cast(game, you, "Opt", "U");
                await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
                await game.ResolveAsync();
                break;
            case "an opponent's spell":
                await ScenarioKit.Cast(game, game.Bob, "Opt", "U");
                break;
        }
        game.AddMana(you, "2U");

        Assert.Equal(open, Offer(game, card) is not null);
    }

    [Fact]
    public async Task ASurgedSpellOpensTheNextOne_AndFlashbackTakesNoSecondPrice()
    {
        // CR 118.9a, 702.117a. Only one alternative cost pays for a spell.
        using var game = NewGame(4);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Opt", "U");
        await game.ResolveAsync();
        var surged = game.Place(you, "Goblin Freerunner", ZoneType.Hand);
        game.AddMana(you, "1R");
        Assert.True(await game.ActAsync(you, Offer(game, surged)!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, surged.Zone);

        var inGraveyard = game.Place(you, "Comparative Analysis", ZoneType.Graveyard);
        await ScenarioKit.Cast(game, you, "Snapcaster Mage", "1U");
        game.Script(you).QueueTargets([inGraveyard]);
        await game.ResolveAsync();
        game.AddMana(you, "2UUU");
        var ways = OfferedPriorityActions.For(game.Context(you), game.Services.Effects).OfType<PriorityAction.CastSpell>()
            .Where(cast => ReferenceEquals(cast.Card, inGraveyard)).ToList();
        Assert.Null(Offer(game, inGraveyard));
        Assert.Single(ways);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AnotherPlayersCommanderOpensFreerunningForWhoeverControlsIt(int seats)
    {
        // CR 702.173a. A commander under your control, not your own commander.
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, format: Majik.Core.Rules.GameFormat.Commander,
            dave: seats > 3 ? seat : null);
        var commander = (Permanent)game.Place(game.Bob, game.CommandersOf(game.Bob)[0]);
        game.Services.Effects.Register(ControlEffects.Gain(commander, game.Alice));
        var cards = new[] { game.Alice, game.Bob }.Select(player =>
        {
            game.AddMana(player, "1U");
            return game.Place(player, "Eagle Vision", ZoneType.Hand);
        }).ToList();

        Hit(game, game.Players[^1], commander);

        Assert.NotNull(Offer(game, cards[0]));
        Assert.False(TurnCastPrice.For(cards[1], game.Players, game.Services.TurnState)?.CanCastFor(cards[1], game.Bob) == true);
    }
}
