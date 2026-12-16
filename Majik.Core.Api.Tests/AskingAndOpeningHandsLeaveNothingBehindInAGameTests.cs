using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6031, step 1 — what a copy of the game would take along of the live one. Asking what a card could be cast as
/// puts no object in the game (CR 712.8a: a card outside the stack and the battlefield has its front face only),
/// and what ran for the opening hands (CR 103.6) is gone once they have been looked at.
/// </summary>
public sealed class AskingAndOpeningHandsLeaveNothingBehindInAGameTests
{
    private sealed class CountedIds : IDeterministicIdSource
    {
        public int Made { get; private set; }

        public Guid NextId()
        {
            Made++;
            return Guid.NewGuid();
        }
    }

    public static TheoryData<string> ModalCards()
    {
        var cards = new TheoryData<string>();
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
            if (EmbeddedCardRepository.Shared.GetByName(name) is { Layout: "modal_dfc" }) cards.Add(name);
        return cards;
    }

    [Theory]
    [MemberData(nameof(ModalCards))]
    public void AskingForABackFace_MakesNothing(string name)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var services = game.Services;
        var before = Registered(services);
        var ids = new CountedIds();

        using (DeterministicIdScope.Push(ids))
        {
            CastFaces.BackFace(card, game.Alice);
            CastFaces.AnyFaceMeets(card, game.Alice, _ => false);
        }

        ids.Made.Should().Be(0, "nothing is made to answer a question about a card");
        Registered(services).Should().Be(before);
    }

    private static (int Triggers, int Effects, int Replacements, int Handlers) Registered(GameServices services) =>
        (services.Triggers.RegisteredCount, services.Effects.EffectCount, services.Replacements.Count,
            ((EventBus)services.EventBus).HandlerCount);

    private const string Leyline = "Leyline of Sanctity";
    private const string Chancellor = "Chancellor of the Tangle";
    private const string Devourer = "Devourer of Destiny";

    private static readonly string[] OpeningHandCards =
        [Leyline, Chancellor, Devourer, "Forest", "Forest", "Forest", "Forest"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterOpeningHands_NoneOfTheirSubscribersIsOnTheBus(bool mulligan)
    {
        // Seven cards, so the opening hand is the whole deck whatever the shuffle.
        using var game = new TestGame(new() { Deck = OpeningHandCards }, new() { Deck = OpeningHandCards });
        if (mulligan) game.Script(game.Alice).QueueMulligan(MulliganDecision.Mulligan);
        foreach (var player in game.Players)
            for (var i = 0; i < 3; i++) game.Script(player).QueueYesNo(true);

        await game.PlayFromStartAsync(turns: 1);

        ((EventBus)game.Services.EventBus).TypedHandlers()
            .Where(h => h.Event == typeof(OpeningHandCheckEvent))
            .Should().BeEmpty("opening hands are looked at once (CR 103.6), and what looked holds every player's agent");
        game.Alice.Zones.Battlefield.GetCards().Select(c => c.Name)
            .Should().Contain(Leyline, "the subscribers ran before they went");
    }

    /// <summary>CR 103.6 — the look at the first upkeep asks the revealer through the game, after its subscriber
    /// has gone.</summary>
    [Fact]
    public async Task Devourer_FirstUpkeepLook_AsksTheRevealerThroughTheGame()
    {
        // Seven Devourers and nothing to do with the rest of the library.
        using var game = new TestGame(
            new() { Deck = [.. Enumerable.Repeat(Devourer, 14)] }, new() { Deck = [.. Enumerable.Repeat("Forest", 14)] });
        var alice = game.Script(game.Alice);
        alice.QueueYesNo(true);
        for (var i = 0; i < 6; i++) alice.QueueYesNo(false);

        await game.PlayFromStartAsync(turns: 1);

        game.Alice.Zones.Exile.GetCards().Should().HaveCount(3, "one of the four was kept, so somebody was asked");
    }

    /// <summary>CR 121.2, 400.7 — "except the first one you draw in each of your draw steps": the first card drawn,
    /// put back and drawn again, is another draw.</summary>
    [Fact]
    public async Task OrcishBowmasters_TheDrawStepCardDrawnAgain_IsAnotherDraw()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Orcish Bowmasters");
        game.Place(game.Bob, "Island");
        game.Place(game.Bob, "Island");
        var first = game.Place(game.Bob, "Brainstorm", ZoneType.Hand);
        var second = game.Place(game.Bob, "Brainstorm", ZoneType.Hand);
        var top = game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
        for (var i = 0; i < 12; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        for (var i = 0; i < 8; i++) game.Script(game.Alice).QueueTargets([game.Bob]);
        var bob = game.Script(game.Bob);
        // Each Brainstorm puts the draw step's card back on top, so that it is the next one drawn.
        for (var i = 0; i < 2; i++)
            bob.QueueChoice(hand => [top, hand.First(c => !ReferenceEquals(c, top) && c is Land)]);
        CastInTheDrawStepOnAnEmptyStack(game, bob, first);
        CastInTheDrawStepOnAnEmptyStack(game, bob, second);
        var drawn = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(game.Bob);

        drawn.Count(e => ReferenceEquals(e.Card, top)).Should().Be(2, "the draw step, then again for the second Brainstorm");
        drawn.Should().HaveCount(7);
        game.Bob.LifeTotal.Should().Be(14, "every draw but the first of the draw step makes Bowmasters deal 1 damage");
    }

    private static void CastInTheDrawStepOnAnEmptyStack(TestGame game, ScriptedAgent agent, ICard card) =>
        agent.QueuePriorityAt(Majik.Core.StateMachine.StepStateType.Draw, _ =>
        {
            if (game.Services.Stack.GetAll().Count == 0) return new PriorityAction.CastSpell(card, []);
            CastInTheDrawStepOnAnEmptyStack(game, agent, card);
            return new PriorityAction.PassAction();
        });
}
