using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6005 — "{cost}, {T}, Sacrifice this artifact: Draw N cards." The costs are paid as the
/// ability is activated (CR 602.2b applying 601.2h), once, by the player who activates it. The
/// ability then resolves on its own (CR 113.7a): the artifact may have left and come back as a new
/// object (CR 400.7), may be under another player's control, and the ability may be a copy that
/// pays nothing (CR 707.10). What resolving does is the draw, for the player who controls the
/// ability (CR 109.5, 121.2); it moves no source again.
/// </summary>
public sealed class SelfMovingActivationInAGameTests
{
    private static readonly string[] Deck =
        ["Forest", "Plains", "Island", "Swamp", "Mountain", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"];

    /// <summary>The four self-sacrificing artifact draws: card, mana that pays the activation, cards drawn.</summary>
    public static TheoryData<string, string, int> Draws => new()
    {
        { "Hedron Archive", "CC", 2 },
        { "Mind Stone", "C", 1 },
        { "Soul-Guide Lantern", "C", 1 },
        { "Vexing Bauble", "C", 1 },
    };

    public static TheoryData<string, string, int, bool, bool> DrawsEverywhere()
    {
        var data = new TheoryData<string, string, int, bool, bool>();
        foreach (var draw in Draws)
            foreach (var stolen in new[] { false, true })
                foreach (var returned in new[] { false, true })
                    data.Add((string)draw[0], (string)draw[1], (int)draw[2], stolen, returned);
        return data;
    }

    private static TestGame ThreeSeats() =>
        new(alice: new TestSeat(Deck: Deck), bob: new TestSeat(Deck: Deck), carol: new TestSeat(Deck: Deck));

    private const string Lantern = "Soul-Guide Lantern";

    /// <summary>The Lantern's "exile target card from a graveyard" as it enters (CR 603.6a): a card for it to take.</summary>
    private static void GiveTheLanternATarget(TestGame game, Player controller) =>
        game.Script(controller).QueueTargets([game.Place(game.Bob, "Swamp", ZoneType.Graveyard)]);

    /// <summary>CR 108.3, 110.2 — <paramref name="owner"/>'s card is put onto the battlefield under
    /// <paramref name="controller"/>'s control by the zone service's move.</summary>
    private static async Task<Permanent> PutAsync(TestGame game, Player owner, Player controller, string name)
    {
        if (owner == controller) return (Permanent)game.Place(owner, name);
        var card = (Permanent)game.Place(owner, name, ZoneType.Graveyard);
        if (name == Lantern) GiveTheLanternATarget(game, controller);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, controller);
        if (name == Lantern) await game.ResolveAsync();
        return card;
    }

    /// <summary>CR 400.7 — the card comes back before the ability resolves, a new object under its owner's control.</summary>
    private static void Return(TestGame game, Card card, Player owner, ZoneType from = ZoneType.Graveyard)
    {
        if (card.Name == Lantern) GiveTheLanternATarget(game, owner);
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, ZoneType.Battlefield, owner);
    }

    private static ActivatedAbility DrawAbility(Permanent artifact) =>
        artifact.Abilities.OfType<ActivatedAbility>().Single(a => a.Costs.OfType<ManaCostCost>().Any());

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    [Theory]
    [MemberData(nameof(DrawsEverywhere))]
    public async Task TheCostIsPaidOnce_AndWhatResolvesDrawsForTheControllerOfTheAbility(
        string name, string mana, int cards, bool stolen, bool returned)
    {
        using var game = ThreeSeats();
        var owner = game.Alice;
        var payer = stolen ? game.Carol : game.Alice;
        var artifact = await PutAsync(game, owner, payer, name);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        game.AddMana(payer, mana);
        (await game.ActivateAsync(payer, DrawAbility(artifact))).Should().BeTrue();

        // CR 602.2b, 601.2h — paid before anyone has priority, by the player who activated.
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        sacrificed.Should().ContainSingle().Which.Should().Match<PermanentSacrificedEvent>(
            e => e.SacrificedCard == artifact && e.SacrificingPlayer == payer);

        if (returned) Return(game, artifact, owner);
        var back = artifact.Ref;
        await game.ResolveAsync();

        // CR 109.5, 121.2 — the ability's controller draws; nobody else does.
        Hand(payer).Should().Be(cards);
        game.Players.Where(p => p != payer).Should().OnlyContain(p => Hand(p) == 0);
        drawn.Should().HaveCount(cards).And.OnlyContain(e => e.Player == payer);

        // CR 400.7 — a returned artifact is a new object this ability does not know: it is left alone.
        sacrificed.Should().ContainSingle();
        artifact.Ref.Should().Be(back);
        artifact.Zone.Should().Be(returned ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (returned) artifact.Controller.Should().BeSameAs(owner);
    }

    [Theory]
    [MemberData(nameof(DrawsEverywhere))]
    public async Task ACopyOfTheActivationPaysNothingAndDrawsForItsOwnController(
        string name, string mana, int cards, bool stolen, bool returned)
    {
        using var game = ThreeSeats();
        var owner = game.Alice;
        var payer = stolen ? game.Carol : game.Alice;
        var artifact = await PutAsync(game, owner, payer, name);
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        game.AddMana(payer, mana);
        (await game.ActivateAsync(payer, DrawAbility(artifact))).Should().BeTrue();
        var original = (StackActivation)game.Services.Stack.Top!;
        Majik.Core.Stack.OntoTheStack.CopyActivation(game.Services.Stack, original, game.Bob, game.Services.EventBus);
        if (returned) Return(game, artifact, owner);
        await game.ResolveAsync();

        // CR 707.10 — the copy was not activated, so it paid no cost: one sacrifice for the two of them.
        sacrificed.Should().ContainSingle();
        Hand(game.Bob).Should().Be(cards);
        Hand(payer).Should().Be(cards);
        artifact.Zone.Should().Be(returned ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSweepOfTheLanternExilesTheOpponentsGraveyardsAndMovesNoSourceAgain(bool returned)
    {
        using var game = ThreeSeats();
        var lantern = await PutAsync(game, game.Alice, game.Carol, "Soul-Guide Lantern");
        var alicesGrave = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var bobsGrave = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var carolsGrave = game.Place(game.Carol, "Memnite", ZoneType.Graveyard);
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        var sweep = lantern.Abilities.OfType<ActivatedAbility>().Single(a => !a.Costs.OfType<ManaCostCost>().Any());
        (await game.ActivateAsync(game.Carol, sweep)).Should().BeTrue();
        lantern.Zone.Should().Be(ZoneType.Graveyard);
        if (returned) Return(game, lantern, game.Alice);
        await game.ResolveAsync();

        // CR 109.5 — "each opponent" is read for the player who controls the ability.
        alicesGrave.Zone.Should().Be(ZoneType.Exile);
        bobsGrave.Zone.Should().Be(ZoneType.Exile);
        carolsGrave.Zone.Should().Be(ZoneType.Graveyard);
        sacrificed.Should().ContainSingle();
        lantern.Zone.Should().Be(returned ? ZoneType.Battlefield : ZoneType.Exile,
            returned ? "the new object is not what was sacrificed" : "its owner's graveyard is an opponent's");
    }

    [Fact]
    public async Task TheDrawOfTheLanternIsNotTheSweep()
    {
        using var game = ThreeSeats();
        var lantern = await PutAsync(game, game.Alice, game.Alice, "Soul-Guide Lantern");
        var graveyard = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        game.AddMana(game.Alice, "C");
        (await game.ActivateAsync(game.Alice, DrawAbility(lantern))).Should().BeTrue();
        await game.ResolveAsync();
        graveyard.Zone.Should().Be(ZoneType.Graveyard);
        Hand(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData("Hedron Archive", "C")]
    [InlineData("Mind Stone", "")]
    public async Task ThePaymentIsRefusedWithoutSpendingWhatItCannotPay(string name, string mana)
    {
        using var game = ThreeSeats();
        var artifact = await PutAsync(game, game.Alice, game.Alice, name);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        // CR 118.3, 601.2h — not enough mana: nothing is sacrificed and nothing is spent.
        (await game.ActivateAsync(game.Alice, DrawAbility(artifact))).Should().BeFalse();
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        sacrificed.Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Fact]
    public async Task ATappedArtifactCannotPayItsOwnTapCost_AndSomeoneElsesCannotActivateIt()
    {
        using var game = ThreeSeats();
        var artifact = await PutAsync(game, game.Alice, game.Alice, "Mind Stone");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Alice, "CC");
        artifact.Tap();
        (await game.ActivateAsync(game.Alice, DrawAbility(artifact))).Should().BeFalse("CR 602.5a: {T} needs an untapped source");
        artifact.Untap();
        game.AddMana(game.Bob, "CC");
        (await game.ActivateAsync(game.Bob, DrawAbility(artifact))).Should().BeFalse("CR 602.2: only its controller activates it");
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        sacrificed.Should().BeEmpty();
    }

    [Fact]
    public async Task ACounteredActivationRefundsNothingAndDrawsNothing()
    {
        using var game = ThreeSeats();
        var artifact = await PutAsync(game, game.Alice, game.Alice, "Mind Stone");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Alice, "C");
        (await game.ActivateAsync(game.Alice, DrawAbility(artifact))).Should().BeTrue();
        var tale = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "UUU1");
        (await game.CastAsync(game.Bob, tale, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        // CR 118.12, 701.5 — the costs stay paid; the ability did nothing.
        sacrificed.Should().ContainSingle();
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        Hand(game.Alice).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARestInPeaceRedirectsTheSacrificeOnce_AndTheAbilityStillDraws(bool returned)
    {
        using var game = ThreeSeats();
        await game.EnterAsync(game.Bob, "Rest in Peace");
        await game.ResolveAsync();
        var artifact = await PutAsync(game, game.Alice, game.Carol, "Hedron Archive");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Carol, "CC");
        (await game.ActivateAsync(game.Carol, DrawAbility(artifact))).Should().BeTrue();
        artifact.Zone.Should().Be(ZoneType.Exile);
        if (returned) Return(game, artifact, game.Alice, ZoneType.Exile);
        await game.ResolveAsync();

        sacrificed.Should().ContainSingle();
        Hand(game.Carol).Should().Be(2);
        Hand(game.Alice).Should().Be(0);
        artifact.Zone.Should().Be(returned ? ZoneType.Battlefield : ZoneType.Exile);
    }

    [Theory]
    [InlineData("owner", 1)]
    [InlineData("payer", 0)]
    [InlineData("bystander", 1)]
    public async Task ASeatLeavingBeforeItResolvesNeverPaysAgain(string leaves, int cardsDrawn)
    {
        using var game = ThreeSeats();
        var artifact = await PutAsync(game, game.Alice, game.Carol, "Mind Stone");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Carol, "C");
        (await game.ActivateAsync(game.Carol, DrawAbility(artifact))).Should().BeTrue();

        // CR 800.4a — what a player who leaves controlled goes with them; what another controls stays.
        var leaving = leaves == "owner" ? game.Alice : leaves == "payer" ? game.Carol : game.Bob;
        var departed = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await departed;

        sacrificed.Should().ContainSingle("the cost was paid once, as it was activated");
        Hand(game.Carol).Should().Be(cardsDrawn);
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("Mind Stone", "C", 1, 1)]
    [InlineData("Mind Stone", "C", 1, 16)]
    [InlineData("Mind Stone", "C", 1, 64)]
    [InlineData("Hedron Archive", "CC", 2, 16)]
    public async Task EachActivationMovesOneArtifactAndDrawsOnlyItsCards_WhateverTheNumberOfThem(string name, string mana, int cards, int count)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: Enumerable.Repeat("Forest", 200).ToArray()));
        var artifacts = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, name)).ToList();
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var moved = game.Record<CardMovedEvent>();
        foreach (var artifact in artifacts)
        {
            game.AddMana(game.Alice, mana);
            (await game.ActivateAsync(game.Alice, DrawAbility(artifact))).Should().BeTrue();
        }
        sacrificed.Should().HaveCount(count, "one sacrifice for each activation, as it is paid");
        var movesBeforeResolution = moved.Count;
        movesBeforeResolution.Should().Be(count, "the payment is the only move of each artifact");
        await game.ResolveAsync();

        moved.Count.Should().Be(movesBeforeResolution, "resolving moves no artifact again; a draw is announced by its own event");
        drawn.Should().HaveCount(count * cards);
        sacrificed.Should().HaveCount(count);
        Hand(game.Alice).Should().Be(count * cards);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADredgeOfferedForTheDrawIsAnsweredAfterThePaymentAndTheCostIsNotPaidAgain(bool accept)
    {
        using var game = ThreeSeats();
        var artifact = await PutAsync(game, game.Alice, game.Carol, "Hedron Archive");
        var imp = game.Place(game.Carol, "Stinkweed Imp", ZoneType.Graveyard);
        for (var i = 0; i < 8; i++) game.Place(game.Carol, "Forest", ZoneType.Library);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var library = game.Carol.Zones.Library.Count;
        game.AddMana(game.Carol, "CC");
        (await game.ActivateAsync(game.Carol, DrawAbility(artifact))).Should().BeTrue();
        Return(game, artifact, game.Alice);
        // The first draw is offered the dredge; declined, the second is offered it too.
        game.Script(game.Carol).QueueYesNo(accept);
        if (!accept) game.Script(game.Carol).QueueYesNo(false);
        await game.ResolveAsync();

        sacrificed.Should().ContainSingle();
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        (imp.Zone == ZoneType.Hand).Should().Be(accept);
        Hand(game.Carol).Should().Be(2, "one draw is the dredge's card, the other a drawn card");
        game.Carol.Zones.Library.Count.Should().Be(library - (accept ? 5 + 1 : 2), "a dredge mills five and replaces one draw");
    }
}
