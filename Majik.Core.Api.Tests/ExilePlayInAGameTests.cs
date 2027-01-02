using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5890 — CR 116.2a, 305.1, 305.2, 400.7, 513.1, 514.2: "you may play that card" from exile. A land that was
/// exiled this way is played as any land is (its timing and the land drop are the ordinary ones), by the player the
/// permission was given to, and the permission ends when its duration does or when the card leaves exile. Three
/// seats; a copy of the game keeps the permission and its end.
/// </summary>
public sealed class ExilePlayInAGameTests
{
    private const string Inti = "Inti, Seneschal of the Sun";

    // ── The land is played (CR 305.1, 116.2a, 305.2) ────────────────────

    /// <summary>The land play of an exiled land is offered to the client and to a bot through the one list, and
    /// played as a land is: onto the battlefield, using the turn's land drop.</summary>
    [Fact]
    public async Task Abbot_TheExiledForest_IsOfferedToItsPlayerAndPlayedAsALand()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var second = game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.SetTurn(game.Alice);

        await game.EnterAsync(game.Alice, "Abbot of Keral Keep");
        await game.ResolveAsync();

        forest.Zone.Should().Be(ZoneType.Exile);
        Offered(game, game.Alice).Should().Contain(forest.InstanceId, "the client is offered it");
        BotOffers(game, game.Alice).Should().Contain(forest.InstanceId, "the bot is offered what the client is");

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();

        forest.Zone.Should().Be(ZoneType.Battlefield);
        Offered(game, game.Alice).Should().BeEmpty("CR 305.2 — the turn's land drop is used");
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(second))).Should().BeFalse();
        second.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 116.2a, 305.1 — a permission changes where a land is played from, not when: a main phase of its
    /// player's own turn, with the stack empty.</summary>
    [Fact]
    public async Task Abbot_TheExiledForest_IsPlayedOnlyWhenALandMayBe()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, "Abbot of Keral Keep");
        await game.ResolveAsync();

        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        Offered(game, game.Alice).Should().BeEmpty("no land is played in combat");
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeFalse();

        game.SetTurn(game.Bob);
        Offered(game, game.Alice).Should().BeEmpty("no land is played on an opponent's turn");
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeFalse();
        forest.Zone.Should().Be(ZoneType.Exile);

        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();
    }

    /// <summary>CR 514.2 — "until end of turn": the cleanup step takes the permission away, the land with it.</summary>
    [Fact]
    public async Task Abbot_TheExiledForest_IsNoLongerPlayableAfterTheTurn()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, "Abbot of Keral Keep");
        await game.ResolveAsync();

        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(game.Alice, turn: 3);

        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        forest.RuntimeExileCastAllowedCaster.Should().BeNull();
        Offered(game, game.Alice).Should().BeEmpty();
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeFalse();
        forest.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 400.7 — the permission is the exiled object's: a card that has left exile and been exiled again
    /// is a new object, with none.</summary>
    [Fact]
    public async Task Abbot_TheForest_ThatLeftExileAndWasExiledAgain_HasNoPermission()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, "Abbot of Keral Keep");
        await game.ResolveAsync();
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();

        game.Leave(forest, ZoneType.Exile);

        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        Offered(game, game.Alice).Should().BeEmpty();
    }

    /// <summary>CR 400.7, 514.2 — an earlier permission's end does not take away a later one granted on the card
    /// when it has left exile and come back.</summary>
    [Fact]
    public async Task AnEndingPermission_DoesNotTakeAwayALaterOneOnTheSameCard()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, "Abbot of Keral Keep");
        await game.ResolveAsync();
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();
        game.Leave(forest, ZoneType.Exile);
        ExilePlayPermission.Grant(forest, game.Bob, PermittedCastPrice.ItsManaCost);

        await game.BeginStepAsync(StepStateType.Cleanup);

        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Bob,
            "Abbot's permission ended with the card's first time in exile");
    }

    // ── The permission belongs to the player it was given to (CR 109.5, 113.7a, 400.7) ────

    /// <summary>"When this artifact enters or leaves the battlefield": a leaves trigger of a permanent that changed
    /// control belongs to its last controller, whose library is exiled from and who may play the card.</summary>
    [Fact]
    public async Task Synthesizer_LeavingUnderAnotherPlayer_GivesThePermissionToThatPlayer()
    {
        using var game = new TestGame();
        var alices = game.Place(game.Alice, "Forest", ZoneType.Library);
        var bobs = game.Place(game.Bob, "Mountain", ZoneType.Library);
        game.SetTurn(game.Alice);
        var synthesizer = (Permanent)await game.EnterAsync(game.Alice, "Experimental Synthesizer");
        await game.ResolveAsync();
        alices.Zone.Should().Be(ZoneType.Exile);
        alices.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Alice);
        synthesizer.ChangeController(game.Bob);

        game.Leave(synthesizer, ZoneType.Graveyard);
        await game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Exile);
        bobs.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Bob, "\"you\" is who controlled it as it left");
        bobs.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Bob);
        game.Alice.Zones.Exile.GetCards().Should().NotContain(bobs);
    }

    /// <summary>CR 113.7a — the ability of a source that has left the battlefield still resolves, and its player
    /// plays the card.</summary>
    [Fact]
    public async Task Synthesizer_LeavingOnItsControllersTurn_LetsItsControllerPlayTheCard()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var next = game.Place(game.Alice, "Plains", ZoneType.Library);
        game.SetTurn(game.Alice);
        var synthesizer = (Permanent)await game.EnterAsync(game.Alice, "Experimental Synthesizer");
        await game.ResolveAsync();

        game.Leave(synthesizer, ZoneType.Graveyard);
        await game.ResolveAsync();

        next.Zone.Should().Be(ZoneType.Exile);
        Offered(game, game.Alice).Should().Contain(next.InstanceId);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Synthesizer_SacrificeMakesAVigilantSamuraiAndExilesTheNextCard(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Plains", ZoneType.Library);
        var synthesizer = (Permanent)await game.EnterAsync(you, "Experimental Synthesizer");
        await game.ResolveAsync();
        var next = Assert.Single(you.Zones.Library.CardsView);

        await game.EnterAsync(game.Bob, "Ornithopter");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Library, next.Zone);

        var create = Assert.Single(synthesizer.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>());
        game.AddMana(you, "CCR");
        game.SetTurn(you, StepStateType.Upkeep);
        Assert.False(await game.ActivateAsync(you, create));
        game.SetTurn(you);
        Assert.True(await game.ActivateAsync(you, create));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, synthesizer.Zone);
        Assert.Equal(ZoneType.Exile, next.Zone);
        Assert.Contains(next.InstanceId, Offered(game, you));
        var samurai = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Creature>(), card => card.IsToken);
        Assert.True(samurai.HasSubtype(CardSubtype.Samurai));
        Assert.True(samurai.HasEffectiveKeyword("Vigilance"));
        Assert.Equal(ManaColor.White, Assert.Single(CardColors.GetColors(samurai)));
        Assert.Equal((2, 2), (samurai.GetEffectivePower(), samurai.GetEffectiveToughness()));
    }

    // ── "Until your next end step" (CR 513.1, 514.2) ────────────────────

    /// <summary>Given on an opponent's turn, it ends at its player's first End step after, not at the second: not at
    /// either opponent's End step on the way (three seats).</summary>
    [Fact]
    public async Task Inti_GivenOnAnOpponentsTurn_EndsAtItsControllersNextEndStep()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Alice, Inti);
        game.SetTurn(game.Bob, turn: 2);

        var exiled = await DiscardToInti(game);
        Holds(exiled, game.Alice).Should().BeTrue();

        await game.BeginStepAsync(StepStateType.End);
        Holds(exiled, game.Alice).Should().BeTrue("Bob's End step is not Alice's");
        game.SetTurn(game.Carol, turn: 3);
        await game.BeginStepAsync(StepStateType.End);
        Holds(exiled, game.Alice).Should().BeTrue("nor is Carol's");

        game.SetTurn(game.Alice, turn: 4);
        await game.BeginStepAsync(StepStateType.End);
        Holds(exiled, game.Alice).Should().BeFalse("the first End step of Alice's after it was given");
    }

    /// <summary>Given on its player's own turn before that turn's End step, the next one is this turn's.</summary>
    [Fact]
    public async Task Inti_GivenOnItsControllersOwnTurn_EndsAtThatTurnsEndStep()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Inti);
        game.SetTurn(game.Alice, turn: 1);

        var exiled = await DiscardToInti(game);
        Holds(exiled, game.Alice).Should().BeTrue();
        await game.BeginStepAsync(StepStateType.End);

        Holds(exiled, game.Alice).Should().BeFalse("this turn's End step is Alice's next");
    }

    /// <summary>Given on its player's own turn once that turn's End step has begun, it lasts to the next End step
    /// of theirs, through every other seat's turn.</summary>
    [Fact]
    public async Task Inti_GivenInItsControllersEndStep_LastsToTheirNextEndStep()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Alice, Inti);
        game.SetTurn(game.Alice, StepStateType.End, turn: 1);

        var exiled = await DiscardToInti(game);
        await game.BeginStepAsync(StepStateType.Cleanup);
        Holds(exiled, game.Alice).Should().BeTrue("Alice's End step this turn has begun already");
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        game.SetTurn(game.Carol, turn: 3);
        await game.BeginStepAsync(StepStateType.End);
        Holds(exiled, game.Alice).Should().BeTrue("Alice has had no End step since");

        game.SetTurn(game.Alice, turn: 4);
        await game.BeginStepAsync(StepStateType.End);
        Holds(exiled, game.Alice).Should().BeFalse();
    }

    // ── "This turn", and a land ─────────────────────────────────────────

    /// <summary>"You may play the exiled card this turn" takes a land too, and ends with the turn.</summary>
    [Fact]
    public async Task ExpressiveIteration_TheExiledLand_IsPlayedThisTurnOnly()
    {
        using var game = new TestGame();
        var one = game.Place(game.Alice, "Island", ZoneType.Library);
        var two = game.Place(game.Alice, "Mountain", ZoneType.Library);
        var three = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        await Families.ScenarioKit.Cast(game, game.Alice, "Expressive Iteration", "UR");

        await game.ResolveAsync();

        one.Zone.Should().Be(ZoneType.Hand);
        two.Zone.Should().Be(ZoneType.Library, "put on the bottom");
        three.Zone.Should().Be(ZoneType.Exile);
        Offered(game, game.Alice).Should().Contain(three.InstanceId);

        await game.BeginStepAsync(StepStateType.Cleanup);
        Offered(game, game.Alice).Should().NotContain(three.InstanceId, "this turn's cleanup ended it");
        three.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    // ── A card of another player's (Fallen Shinobi; CR 108.3, 109.5, 110.2a) ────

    /// <summary>Fallen Shinobi, owned by Alice and controlled by Carol, exiles the top two cards of Bob's library:
    /// Carol may play them, and the land is Bob's card under Carol's control.</summary>
    [Fact]
    public async Task Shinobi_UnderAnotherController_LetsThatPlayerPlayTheVictimsLand()
    {
        using var game = new TestGame(carol: new());
        var (land, spell) = await ShinobiHits(game, controller: game.Carol!);

        land.Zone.Should().Be(ZoneType.Exile);
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Carol, "\"you\" is the ability's controller");
        spell.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Carol);
        Offered(game, game.Alice).Should().BeEmpty("Alice only owns Fallen Shinobi");
        Offered(game, game.Bob).Should().BeEmpty("Bob only owns the card");
        Offered(game, game.Carol!).Should().Equal(land.InstanceId);

        (await game.ActAsync(game.Carol!, new PriorityAction.PlayLand(land))).Should().BeTrue();

        land.Zone.Should().Be(ZoneType.Battlefield);
        land.Controller.Should().BeSameAs(game.Carol, "CR 110.2a — who played it");
        land.Owner.Should().BeSameAs(game.Bob);
        game.Carol!.Zones.Battlefield.GetCards().Should().Contain(land);
        game.Bob.Zones.Exile.GetCards().Should().NotContain(land);

        game.Leave(land, ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(land, "CR 404.2 — its owner's graveyard");
    }

    /// <summary>The bot's own land pick finds the land it may play in an opponent's exile, and no land another
    /// player may play.</summary>
    [Fact]
    public async Task Shinobi_TheBotPicksTheLandItMayPlay_AndNoOtherPlayers()
    {
        using var game = new TestGame(carol: new());
        var (land, _) = await ShinobiHits(game, controller: game.Alice);

        var pick = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice), default);
        pick.Should().BeOfType<PriorityAction.PlayLand>().Which.Land.Should().BeSameAs(land);

        game.SetTurn(game.Carol!);
        var carols = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Carol), default);
        carols.Should().NotBeOfType<PriorityAction.PlayLand>("the permission is Alice's");
    }

    /// <summary>CR 514.2 — at the turn's cleanup nobody may play either card.</summary>
    [Fact]
    public async Task Shinobi_TheTurnsCleanup_EndsBothPermissions()
    {
        using var game = new TestGame(carol: new());
        var (land, spell) = await ShinobiHits(game, controller: game.Alice);

        await game.BeginStepAsync(StepStateType.Cleanup);

        land.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        spell.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    // ── "Until the end of your next turn", and a land (CR 514.2) ────────

    /// <summary>The whole batch ends with one end: the land half as well as the cast half.</summary>
    [Theory]
    [InlineData("Light Up the Stage")]
    [InlineData("Reckless Impulse")]
    public async Task ABatchUntilTheEndOfYourNextTurn_EndsForTheLandToo(string name)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Plains", ZoneType.Library); // his turn draws it
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, name == "Light Up the Stage" ? "2R" : "1R");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        await game.BeginStepAsync(StepStateType.Cleanup);
        await game.RunTurnAsync(game.Bob, turn: 2);
        game.SetTurn(game.Alice, turn: 3);
        Offered(game, game.Alice).Should().Equal(forest.InstanceId);

        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(game.Alice, turn: 5);

        Offered(game, game.Alice).Should().BeEmpty("the permission ended with Alice's next turn");
        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>Alice's Fallen Shinobi, under <paramref name="controller"/>, deals combat damage to Bob on their
    /// turn: Bob's top two cards, a land and a spell, are exiled.</summary>
    private static async Task<(Card Land, Card Spell)> ShinobiHits(TestGame game, Player controller)
    {
        var land = game.Place(game.Bob, "Forest", ZoneType.Library);
        var spell = game.Place(game.Bob, "Memnite", ZoneType.Library);
        game.SetTurn(controller);
        var shinobi = (Permanent)game.Place(game.Alice, "Fallen Shinobi");
        if (!ReferenceEquals(controller, game.Alice)) shinobi.ChangeController(controller);
        game.Services.EventBus.Publish(new CombatDamageDealtEvent(shinobi, game.Bob, 5));
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Exile);
        return (land, spell);
    }

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    /// <summary>Alice's discard (Fear of Missing Out entering), which Inti answers by exiling the top card of her
    /// library. The card exiled.</summary>
    private static async Task<Card> DiscardToInti(TestGame game)
    {
        var discarded = (Card)game.Place(game.Alice, "Memnite", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discarded);
        var before = game.Alice.Zones.Exile.GetCards().ToList();

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        return (Card)game.Alice.Zones.Exile.GetCards().Except(before).Single();
    }

    private static bool Holds(Card card, Player player) =>
        ReferenceEquals(card.RuntimeExileCastAllowedCaster, player);

    private static IReadOnlyList<Guid> Offered(TestGame game, Player seat) =>
        PriorityLegalActions.Build(game.Context(seat)).PlayableLandIds;

    private static IReadOnlyList<Guid> BotOffers(TestGame game, Player seat) =>
        OfferedPriorityActions.For(game.Context(seat)).OfType<PriorityAction.PlayLand>()
            .Select(a => a.Land.InstanceId).ToList();
}
