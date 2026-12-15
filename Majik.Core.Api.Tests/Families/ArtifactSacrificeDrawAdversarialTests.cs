using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5996 — the cases the generated games of <see cref="ArtifactSacrificeDrawProofTests"/> cannot arrange for "{mana}, {T},
/// Sacrifice this artifact: Draw N cards.": a payment that does not pay, a source that cannot tap, a counter, a copy of the
/// stacked activation, a player who concedes after paying (CR 602.2b, 601.2h, 118.3, 608.2, 707.10, 800.4a), at three seats.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ArtifactSacrificeDrawAdversarialTests
{
    private const string Locket = "Azorius Locket"; // four {W/U}, two cards
    private const string Capsule = "Courier's Capsule"; // {1}{U}, two cards
    private const string Stone = "Mind Stone"; // {1}, one card

    private static TestGame ThreeSeats() => new(
        new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library));

    private static (string Mana, int Cards) Line(string name) =>
        ArtifactSacrificeDrawGame.Parse(ArtifactSacrificeDrawProofTests.Family.LinesOf(name).Single().Parameters);

    private static IReadOnlyList<string> Hand(Player player) => [.. player.Zones.Hand.GetCards().Select(c => c.Name)];

    private static IReadOnlyList<string> Top(Player player, int cards) =>
        [.. player.Zones.Library.GetCards().Take(cards).Select(c => c.Name)];

    // ── What pays and what does not (CR 107.4, 118.3, 602.2b, 605.1a) ───

    // A hybrid symbol is paid with either of its colors, alone or in any mixture, and with nothing else.
    [Theory]
    [InlineData("{W}{W}{W}{W}", true)]
    [InlineData("{U}{U}{U}{U}", true)]
    [InlineData("{W}{U}{W}{U}", true)]
    [InlineData("{U}{U}{U}{W}", true)]
    [InlineData("{W}{W}{W}", false)]
    [InlineData("{W}{W}{W}{B}", false)]
    [InlineData("{B}{B}{B}{B}", false)]
    [InlineData("{C}{C}{C}{C}", false)]
    public async Task AHybridCost_IsPaidByEitherColorAndNothingElse_AndARefusalSpendsNothing(string paid, bool works)
    {
        using var game = ThreeSeats();
        var locket = (Permanent)game.Place(game.Alice, Locket);
        var ability = ArtifactSacrificeDrawGame.AbilityOf(locket, Line(Locket).Mana);
        game.AddMana(game.Alice, paid);
        var units = game.Alice.ManaPool.Units.Count();
        var before = Snapshot.Of(game);
        var drawn = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, ability)).Should().Be(works);

        if (works)
        {
            game.Alice.ManaPool.Units.Should().BeEmpty();
            locket.Zone.Should().Be(ZoneType.Graveyard);
            await game.ResolveAsync();
            Hand(game.Alice).Should().Equal(ScenarioKit.Library.Take(2));
        }
        else
        {
            game.Alice.ManaPool.Units.Should().HaveCount(units, "a refused activation spends nothing (CR 602.2, 601.2b)");
            locket.Zone.Should().Be(ZoneType.Battlefield);
            locket.IsTapped.Should().BeFalse("nothing is tapped for a cost that was not paid in full");
            game.Services.Stack.GetAll().Should().BeEmpty();
            drawn.Should().BeEmpty();
            Snapshot.Of(game).Should().BeEquivalentTo(before);
        }
    }

    [Fact]
    public async Task ATappedSource_CannotBeActivated_AndNothingIsSpent()
    {
        using var game = ThreeSeats();
        var stone = (Permanent)game.Place(game.Alice, Stone);
        stone.Tap();
        game.AddMana(game.Alice, "{C}{C}");
        var before = Snapshot.Of(game);

        (await game.ActivateAsync(game.Alice, ArtifactSacrificeDrawGame.AbilityOf(stone, "{1}"))).Should().BeFalse("{T} cannot be paid (CR 602.5a)");

        game.Alice.ManaPool.Units.Should().HaveCount(2);
        stone.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.GetAll().Should().BeEmpty();
        Snapshot.Of(game).Should().BeEquivalentTo(before);
    }

    // CR 605.1a, 602.2b — tapping the Locket for its mana taps it: the {T} of its other ability can no longer be paid.
    [Fact]
    public async Task ALocketTappedForMana_CannotThenPayItsOwnTapCost()
    {
        using var game = ThreeSeats();
        var locket = (Permanent)game.Place(game.Alice, Locket);
        var mana = locket.Abilities.OfType<ManaAbility>().First();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(locket, mana))).Should().BeTrue();
        locket.IsTapped.Should().BeTrue();
        game.AddMana(game.Alice, "{W}{W}{W}{W}");
        var units = game.Alice.ManaPool.Units.Count();

        (await game.ActivateAsync(game.Alice, ArtifactSacrificeDrawGame.AbilityOf(locket, Line(Locket).Mana))).Should().BeFalse();

        game.Alice.ManaPool.Units.Should().HaveCount(units);
        locket.Zone.Should().Be(ZoneType.Battlefield);
        Hand(game.Alice).Should().BeEmpty();
    }

    // CR 602.2: only the player who controls the artifact may activate its ability.
    [Fact]
    public async Task OnlyTheControllerActivates_NotTheOwnerWhoLostIt_NorAnotherSeat()
    {
        using var game = ThreeSeats();
        var stone = ScenarioKit.Steal(game, game.Bob, game.Carol, Stone);
        stone.Controller.Should().BeSameAs(game.Carol);
        var ability = ArtifactSacrificeDrawGame.AbilityOf(stone, "{1}");
        game.AddMana(game.Bob, "{C}");
        game.AddMana(game.Alice, "{C}");

        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse("its owner no longer controls it (CR 108.3, 109.4)");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();

        stone.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Bob.ManaPool.Units.Should().HaveCount(1);
    }

    // CR 302.6 is a rule about creatures: an artifact that is not a creature can use {T} the turn it comes under your control.
    [Theory]
    [InlineData(Stone)]
    [InlineData(Capsule)]
    [InlineData(Locket)]
    public async Task ANonCreatureArtifactNewlyControlled_ActivatesAtOnce(string name)
    {
        using var game = ThreeSeats();
        var artifact = ScenarioKit.Steal(game, game.Alice, game.Carol, name);
        artifact.Controller.Should().BeSameAs(game.Carol);
        var (mana, cards) = Line(name);

        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Carol, artifact, mana, cards);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);

        artifact.Zone.Should().Be(ZoneType.Graveyard);
        artifact.Owner.Should().BeSameAs(game.Alice, "the sacrificed card goes to its owner's graveyard (CR 701.21a)");
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(artifact);
    }

    // ── The ability is its own object (CR 113.7a, 608.2b, 118.12) ───────

    // The costs were paid: countering the ability gives back nothing, and the draw does not happen.
    [Theory]
    [InlineData(Stone)]
    [InlineData(Capsule)]
    [InlineData(Locket)]
    public async Task ACounteredAbility_GivesNothingBack_AndDrawsNothing(string name)
    {
        using var game = ThreeSeats();
        var artifact = (Permanent)game.Place(game.Alice, name);
        var (mana, cards) = Line(name);
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var stack = game.Services.Stack;
            game.Script(game.Bob).QueueTargets([new StackEntry(stack.Top!, stack.TopEntryId!.Value)]);
            return new PriorityAction.CastSpell(counter, []);
        });
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Alice, artifact, mana, cards);

        await game.ResolveAsync();

        Hand(game.Alice).Should().BeEmpty($"the draw of {cards} did not happen");
        activation.Drawn.Should().BeEmpty();
        artifact.Zone.Should().Be(ZoneType.Graveyard, "the sacrifice is not undone");
        game.Alice.ManaPool.Units.Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
        counter.Zone.Should().Be(ZoneType.Graveyard, "Tale's End was cast and resolved");
        game.Bob.ManaPool.Units.Should().BeEmpty();
        Hand(game.Bob).Should().BeEmpty();
        Hand(game.Carol).Should().BeEmpty();
    }

    // CR 707.10 — a copy of the ability on the stack, made for another seat, is a second ability with the same effect and no cost:
    // one payment and one sacrifice in all, N cards for each controller, the copy's controller first (last in, first out).
    [Theory]
    [InlineData(Stone)]
    [InlineData(Capsule)]
    [InlineData(Locket)]
    public async Task ACopyOfTheStackedActivation_DrawsForItsOwnController_WithNoSecondPayment(string name)
    {
        using var game = ThreeSeats();
        var artifact = (Permanent)game.Place(game.Alice, name);
        var (mana, cards) = Line(name);
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Alice, artifact, mana, cards);
        var original = (StackActivation)game.Services.Stack.Top!;
        var topBob = Top(game.Bob, cards);

        OntoTheStack.CopyActivation(game.Services.Stack, original, game.Bob, game.Services.EventBus);
        game.Services.Stack.GetAll().Should().HaveCount(2);
        await game.ResolveAsync();

        activation.Sacrificed.Should().ContainSingle("a copy pays nothing (CR 707.10)");
        activation.Drawn.Select(d => d.Player).Should().Equal(Enumerable.Repeat(game.Bob, cards).Concat(Enumerable.Repeat(game.Alice, cards)),
            "the copy resolves first, for the seat that controls it");
        Hand(game.Bob).Should().Equal(topBob);
        Hand(game.Alice).Should().Equal(ScenarioKit.Library.Take(cards));
        Hand(game.Carol).Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // ── A seat that leaves the game (CR 800.4a) ─────────────────────────

    // Carol controls Alice's artifact and pays; Alice concedes. The ability is Carol's, so it still resolves for Carol.
    [Fact]
    public async Task TheOwnerConceding_AfterTheControllerPaid_ChangesNothingForTheController()
    {
        using var game = ThreeSeats();
        var artifact = ScenarioKit.Steal(game, game.Alice, game.Carol, Capsule);
        var (mana, cards) = Line(Capsule);
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Carol, artifact, mana, cards);

        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        Hand(game.Carol).Should().Equal(ScenarioKit.Library.Take(cards), "an ability stays on the stack when its source's owner leaves");
        activation.Drawn.Select(d => d.Player).Should().AllBeEquivalentTo(game.Carol);
        Hand(game.Bob).Should().BeEmpty();
    }

    // The controller concedes with the ability on the stack: it leaves with them, and nobody draws.
    [Fact]
    public async Task TheControllerConceding_WithTheAbilityOnTheStack_RemovesIt_AndNobodyDraws()
    {
        using var game = ThreeSeats();
        var artifact = (Permanent)game.Place(game.Carol, Capsule);
        var (mana, cards) = Line(Capsule);
        await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Carol, artifact, mana, cards);

        var concession = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
        game.Services.Stack.GetAll().Should().BeEmpty();
        Hand(game.Alice).Should().BeEmpty();
        Hand(game.Bob).Should().BeEmpty();
    }

    // ── An empty library (CR 121.4, 704.5b) ─────────────────────────────

    // Every attempt to draw is its own: with one card left, the first draws it, the second finds none and the seat loses at the
    // next check; and a draw of an earlier ability the same turn does not change what this one draws.
    [Fact]
    public async Task ADrawOfTwo_WithOneCardLeft_DrawsIt_ThenLosesAtTheNextStateBasedCheck()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), new TestSeat(Deck: ScenarioKit.Library));
        var artifact = (Permanent)game.Place(game.Alice, Capsule);
        var (mana, cards) = Line(Capsule);
        cards.Should().Be(2);

        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, game.Alice, artifact, mana, cards);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Equal(["Forest"]);
        activation.Drawn.Should().ContainSingle("only one card was there to be drawn");
        game.CheckStateBasedActions();
        game.Alice.HasLost.Should().BeTrue("a player who attempted to draw from an empty library loses (CR 704.5b)");
        game.Bob.HasLost.Should().BeFalse();
    }
}
