using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may pay {mana}. If you do, ..." (CR 118.12) around Mind's Eye: who is asked, how often, and what the
/// payment buys. The pairs of the product are played by <c>TriggerProductInAGameTests</c>.</summary>
[Trait("NotAGuard", "plays named cards and fixtures")]
public sealed class MayPayInAGameTests
{
    private const string Theirs = "Whenever an opponent draws a card";

    private static TestGame New(int seats = 2) => seats == 2
        ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
        : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Permanent[] Lands(TestGame game, Player player, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(player, "Wastes"))];

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Fx.DrawCards(player, count);
    }

    private static void Answer(TestGame game, Player player, bool answer, int times)
    {
        for (var i = 0; i < times; i++) game.Script(player).QueueYesNo(answer);
    }

    private static int Hand(Player player) => player.Zones.Hand.Count;

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 1)]
    [InlineData(4, 3)]
    public async Task EachCardAnOpponentDraws_OffersOnePayment(int seats, int cards)
    {
        using var game = New(seats);
        game.Place(game.Alice, "Mind's Eye");
        var lands = Lands(game, game.Alice, 12);
        var draws = cards * (seats - 1);
        Answer(game, game.Alice, true, draws);
        game.SetTurn(game.Alice);
        var before = Hand(game.Alice);

        foreach (var opponent in game.Players.Skip(1)) Draw(game, opponent, cards);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Be(before + draws);
        lands.Count(land => land.IsTapped).Should().Be(draws, "each payment is {1}");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task YourOwnDraw_IsNotAsked(int seats)
    {
        using var game = New(seats);
        game.Place(game.Alice, "Mind's Eye");
        var lands = Lands(game, game.Alice, 3);
        game.SetTurn(game.Alice);
        var before = Hand(game.Alice);

        Draw(game, game.Alice, 2);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Be(before + 2);
        lands.Should().OnlyContain(land => !land.IsTapped);
    }

    // CR 121.3: a draw that does not happen is no draw.
    [Fact]
    public async Task ADrawThatDoesNotHappen_IsNotOffered()
    {
        using var game = New();
        game.Place(game.Alice, "Mind's Eye");
        game.Place(game.Alice, "Spirit of the Labyrinth");
        var lands = Lands(game, game.Alice, 5);
        Answer(game, game.Alice, true, 1);
        game.SetTurn(game.Bob);

        Draw(game, game.Bob, 3);
        await game.ResolveAsync();

        lands.Count(land => land.IsTapped).Should().Be(1);
    }

    [Fact]
    public async Task Declined_NothingIsPaidOrDrawn()
    {
        using var game = New();
        game.Place(game.Alice, "Mind's Eye");
        var lands = Lands(game, game.Alice, 2);
        Answer(game, game.Alice, false, 1);
        game.SetTurn(game.Bob);
        var before = Hand(game.Alice);

        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Be(before);
        lands.Should().OnlyContain(land => !land.IsTapped);
    }

    // CR 118.3: with no way to pay there is no question; nothing is queued, so one would fail the game.
    [Fact]
    public async Task APlayerWhoCannotPay_IsNotAsked()
    {
        using var game = New();
        game.Place(game.Alice, "Mind's Eye");
        game.SetTurn(game.Bob);
        var before = Hand(game.Alice);

        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Be(before);
    }

    // CR 113.7a: the ability does not need its source any more, and the player is still asked.
    [Fact]
    public async Task TheSourceLeaves_TheAbilityStillResolves()
    {
        using var game = New();
        var eye = (Permanent)game.Place(game.Alice, "Mind's Eye");
        Lands(game, game.Alice, 1);
        Answer(game, game.Alice, true, 1);
        game.SetTurn(game.Bob);
        var before = Hand(game.Alice);

        Draw(game, game.Bob, 1);
        game.Leave(eye, ZoneType.Graveyard);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Be(before + 1);
    }

    // CR 603.3d, 608.2b: the target is chosen before the question, and with no legal target left nobody is asked.
    [Fact]
    public async Task WithItsTargetGone_NobodyIsAsked()
    {
        using var game = New();
        var words = "you may pay {2}. If you do, destroy target artifact";
        var source = (Card)Majik.Core.Definitions.DefinitionBuild.Build(
            Majik.Core.Definitions.CardDefinition.Creature("Fixture Listener", "", 2, 8)
                .WithAbility(TriggerProductGame.Frame(Theirs, words)).Build(), game.Alice);
        game.Place(game.Alice, source);
        var lands = Lands(game, game.Alice, 2);
        var rock = (Permanent)game.Place(game.Bob, "Mind Stone");
        game.Script(game.Alice).QueueTargets([rock]);
        game.SetTurn(game.Bob);

        // With the ability on the stack, its target chosen, the artifact leaves (CR 603.3d).
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(rock, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        rock.Zone.Should().Be(ZoneType.Exile, "the artifact left while the ability waited");
        lands.Should().OnlyContain(land => !land.IsTapped);
    }

    [Theory]
    [InlineData("you may pay {X}. If you do, draw a card")]
    [InlineData("you may pay {E}{E}. If you do, draw a card")]
    [InlineData("you may pay 2 life. If you do, draw a card")]
    [InlineData("you may pay any amount of {R}. If you do, draw a card")]
    [InlineData("you may pay {1}. When you do, draw a card")]
    [InlineData("you may pay {1}. If you don't, draw a card")]
    [InlineData("you may pay {1}. If you do, draw a card. If you don't, you lose 1 life")]
    [InlineData("you may pay {1}. If you do, you may draw a card")]
    [InlineData("that player may pay {1}. If they do, draw a card")]
    public void ANearMiss_IsNotRead(string words) =>
        TriggerProductGame.TryFrame(Theirs, words).Should().BeNull();

    private static PaymentOffer Offer(TestGame game, BotIntent intent = BotIntent.CardAdvantage) =>
        PaymentOffer.MayPayIfYouDo(game.Alice, ManaCost.Parse("{1}"), null, "draw a card", intent);

    [Theory]
    [InlineData(2, false, false)] // the 2-mana card in hand needs both lands
    [InlineData(3, false, true)]  // one land is spare
    [InlineData(1, false, true)]  // the card can't be cast anyway
    [InlineData(2, true, true)]   // on another player's turn a creature card waits
    public void TheBot_KeepsManaItNeedsForACard(int lands, bool theirTurn, bool pays)
    {
        using var game = New();
        Lands(game, game.Alice, lands);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.SetTurn(theirTurn ? game.Bob : game.Alice);
        using var scope = game.Game.EnterScope();

        PaymentOfferPolicy.ShouldPay(Offer(game)).Should().Be(pays);
    }

    [Theory]
    [InlineData(BotIntent.CardAdvantage, true)]
    [InlineData(BotIntent.None, false)]
    public void TheBot_PaysOnlyForABenefit(BotIntent intent, bool pays)
    {
        using var game = New();
        Lands(game, game.Alice, 1);
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();

        PaymentOfferPolicy.ShouldPay(Offer(game, intent)).Should().Be(pays);
    }
}
