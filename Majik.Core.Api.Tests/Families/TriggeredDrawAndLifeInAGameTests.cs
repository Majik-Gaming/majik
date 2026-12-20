using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6546 step B — "draw" and "you gain N life" in a triggered line, in real games, where the rules around them bite: an empty
/// library (CR 121.4, 704.5b), each draw replaced on its own (CR 121.2a, 614.11), a life gain that is doubled or prevented
/// (CR 119.7, 614.1), and the ability's controller (CR 603.3a, 109.5) at three seats.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TriggeredDrawAndLifeInAGameTests
{
    private static Permanent Enter(TestGame game, Player owner, string line, Player? controller = null)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _)
            ?? throw new InvalidOperationException($"'{line}' is not read.");
        var definition = CardDefinition.Creature("Fixture Source", "", 3, 8).WithAbility(frame).Build();
        var card = (Card)DefinitionBuild.Build(definition, owner);
        if (controller is null || ReferenceEquals(controller, owner)) return (Permanent)game.Enter(owner, card);
        // CR 108.3, 110.2: an object one player owns enters under another's control.
        game.Place(owner, card, Majik.Core.Zones.ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, Majik.Core.Zones.ZoneType.Hand, Majik.Core.Zones.ZoneType.Battlefield, controller);
        return (Permanent)card;
    }

    private static void StockLibrary(TestGame game, Player player, int count)
    {
        for (var i = 0; i < count; i++) game.Place(player, ScenarioKit.Library[i], Majik.Core.Zones.ZoneType.Library);
    }

    [Fact]
    public async Task ADrawFromAnEmptyLibrary_IsTried_AndTheDrawerLosesAtTheNextCheck()
    {
        using var game = new TestGame();
        var drawn = game.Record<CardDrawnEvent>();

        Enter(game, game.Alice, "When this creature enters, draw a card.");
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.HasLost.Should().BeTrue("a player who tried to draw from an empty library loses (CR 704.5b)");
        game.Bob.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task TwoCardsFromALibraryOfOne_DrawsTheOneAndThenLoses()
    {
        using var game = new TestGame();
        StockLibrary(game, game.Alice, 1);

        Enter(game, game.Alice, "When this creature enters, draw two cards.");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library[0]);
        game.Alice.Zones.Library.GetCards().Should().BeEmpty();
        game.Alice.HasLost.Should().BeTrue();
    }

    [Fact]
    public async Task EachDrawIsReplacedOnItsOwn_SoOnlyTheSecondOfTwoIsSkipped()
    {
        using var game = new TestGame();
        StockLibrary(game, game.Alice, 3);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice && ++attempts == 2, (_, _) => null, oneShot: false));
        var drawn = game.Record<CardDrawnEvent>();

        Enter(game, game.Alice, "When this creature enters, draw three cards.");
        await game.ResolveAsync();

        attempts.Should().Be(3, "the three draws are asked one at a time (CR 121.2a)");
        drawn.Should().HaveCount(2);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library[0], ScenarioKit.Library[1]);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(1);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task ADrawThatIsReplacedEveryTime_DrawsNothing_AndTheEmptyLibraryIsNotTried()
    {
        using var game = new TestGame();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: false));

        Enter(game, game.Alice, "When this creature enters, draw two cards.");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.HasLost.Should().BeFalse("nothing was drawn, so nothing was tried (CR 614.11)");
    }

    [Fact]
    public async Task TheStolenSource_DrawsAndGainsForTheTakerAtThreeSeats()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library));
        var hands = game.Players.Select(p => p.Zones.Hand.GetCards().Count()).ToArray();
        var life = game.Players.Select(p => p.LifeTotal).ToArray();

        Enter(game, game.Alice, "When this creature enters, draw two cards.", controller: game.Carol);
        await game.ResolveAsync();
        Enter(game, game.Bob, "When this creature enters, you gain 3 life.", controller: game.Carol);
        await game.ResolveAsync();

        var seats = game.Players.ToList();
        for (var i = 0; i < seats.Count; i++)
        {
            var taker = ReferenceEquals(seats[i], game.Carol);
            seats[i].Zones.Hand.GetCards().Count().Should().Be(hands[i] + (taker ? 2 : 0), seats[i].Name);
            seats[i].LifeTotal.Should().Be(life[i] + (taker ? 3 : 0), seats[i].Name);
        }
    }

    [Fact]
    public async Task ALifeGainThatIsDoubled_IsDoubledOnce_NotOncePerLife()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);
        var gains = game.Record<LifeChangedEvent>();
        var before = game.Alice.LifeTotal;

        Enter(game, game.Alice, "When this creature enters, you gain 2 life.");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(before + 4);
        gains.Should().ContainSingle(e => e.Player == game.Alice && e.NewLife > e.PreviousLife).Which.NewLife.Should().Be(before + 4);
    }

    [Fact]
    public async Task ALifeGainThatIsPrevented_GainsNothing()
    {
        using var game = new TestGame();
        game.Services.Replacements.Register(new CantGainLife());
        var before = game.Alice.LifeTotal;

        Enter(game, game.Alice, "When this creature enters, you gain 2 life.");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(before, "players can't gain life (CR 119.7)");
    }
}
