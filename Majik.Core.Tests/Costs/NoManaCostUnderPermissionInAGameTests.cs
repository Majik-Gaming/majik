using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5835 — CR 118.6: a mana cost with no mana symbols can't be paid. A
/// permission to play a card ("you may play it", CR 601.3) is not an
/// alternative cost, so it gives no way to cast a card with no mana cost;
/// "without paying its mana cost" is one (CR 118.6a, 118.9) and does.
/// </summary>
[Trait("NotAGuard", "plays its own games")]
public sealed partial class NoManaCostUnderPermissionInAGameTests
{
    /// <summary>The ways the offer reads for <paramref name="card"/> (CR 601.3).</summary>
    private static List<PermittedCast> Permitted(TestGame game, Player player, ICard card)
    {
        var context = game.Context(player);
        using var scope = game.Game.EnterScope();
        return [.. PlayPermissions.Casts(player, game.Players, context.ActivePlayer, context.TurnNumber)
            .Where(c => ReferenceEquals(c.Card, card))];
    }

    /// <summary>Why the offer leaves the way out, or null: the dry run it is built from.</summary>
    private static string? WhyNotOffered(TestGame game, Player player, PermittedCast way)
    {
        var context = game.Context(player);
        using var scope = game.Game.EnterScope();
        return new OfferDryRun(context, game.Services.Effects).WhyNotCast(way.Card, way.Cost, null);
    }

    private static Task<bool> CastAsync(TestGame game, Player player, PermittedCast way) =>
        game.ActAsync(player, new PriorityAction.CastSpell((Card)way.Card, [], AlternativeCost: way.Cost));

    /// <summary>Neither offered nor castable, for the reason CR 118.6 gives, and nothing was paid.</summary>
    private static async Task AssertNoManaCostRefusal(TestGame game, Player caster, Card card)
    {
        var way = Permitted(game, caster, card).Should().ContainSingle().Subject;
        WhyNotOffered(game, caster, way).Should().Contain("CR 118.6");

        (await CastAsync(game, caster, way)).Should().BeFalse("a card with no mana cost can't be cast for it");

        card.Zone.Should().Be(ZoneType.Exile);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        caster.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(land => !land.IsTapped);
    }

    private static async Task AssertCastable(TestGame game, Player caster, Card card)
    {
        var way = Permitted(game, caster, card).Should().ContainSingle().Subject;
        WhyNotOffered(game, caster, way).Should().BeNull();

        (await CastAsync(game, caster, way)).Should().BeTrue();

        card.Zone.Should().Be(ZoneType.Stack);
    }

    private static TestGame OnMyMainPhase(TestSeat? carol = null)
    {
        var game = new TestGame(carol: carol);
        game.SetTurn(game.Alice);
        return game;
    }

    private static void Lands(TestGame game, Player player, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(player, name);
    }

    /// <summary>An impulse grant as an effect stamps it: "you may play it", paying.</summary>
    private static Card Impulse(TestGame game, Player caster, string name, Player? owner = null, bool anyColor = false)
    {
        var card = game.Place(owner ?? caster, name, ZoneType.Exile);
        ExilePlayPermission.Grant(card, caster, PermittedCastPrice.ItsManaCost, anyColor);
        return card;
    }

    [Theory]
    [InlineData("Lotus Bloom")]
    [InlineData("Ancestral Vision")]
    [InlineData("Living End")]
    public async Task APermissionToPlayACardWithNoManaCost_DoesNotLetItBeCast(string name)
    {
        using var game = OnMyMainPhase();
        Lands(game, game.Alice, "Mountain", 3);
        var card = Impulse(game, game.Alice, name);

        await AssertNoManaCostRefusal(game, game.Alice, card);
    }

    [Fact]
    public async Task AbbotOfKeralKeep_ExilesACardWithNoManaCost_ThatCantBeCast()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 2);
        var vision = game.Place(alice, "Ancestral Vision", ZoneType.Library);
        var abbot = game.Place(alice, "Abbot of Keral Keep", ZoneType.Hand);

        (await game.CastAsync(alice, abbot)).Should().BeTrue();
        await game.ResolveAsync();

        vision.Zone.Should().Be(ZoneType.Exile);
        var way = Permitted(game, alice, vision).Should().ContainSingle().Subject;
        WhyNotOffered(game, alice, way).Should().Contain("CR 118.6");
        (await CastAsync(game, alice, way)).Should().BeFalse();
        vision.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task Ragavan_DoesNotLetItsControllerCastAnOpponentsCardWithNoManaCost()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var ragavan = (Permanent)game.Place(alice, "Ragavan, Nimble Pilferer");
        var livingEnd = game.Place(bob, "Living End", ZoneType.Library);

        await AttackThen(game, alice, ragavan, bob, () =>
        {
            livingEnd.Zone.Should().Be(ZoneType.Exile);
            var way = Permitted(game, alice, livingEnd).Should().ContainSingle().Subject;
            WhyNotOffered(game, alice, way).Should().Contain("CR 118.6");
            Permitted(game, carol, livingEnd).Should().BeEmpty("the permission is Alice's");
            Permitted(game, bob, livingEnd).Should().BeEmpty();
        });
    }

    [Fact]
    public async Task RobberOfTheRich_AnyColourMana_DoesNotPayACostThatCantBePaid()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob) = (game.Alice, game.Bob);
        var robber = (Permanent)game.Place(alice, "Robber of the Rich");
        for (var i = 0; i < 3; i++) game.Place(bob, "Island", ZoneType.Hand);
        var bloom = game.Place(bob, "Lotus Bloom", ZoneType.Library);

        await AttackThen(game, alice, robber, bob, () =>
        {
            bloom.Zone.Should().Be(ZoneType.Exile);
            bloom.RuntimeExileCastSpendAsAnyColor.Should().BeTrue("CR 609.4b");
            var way = Permitted(game, alice, bloom).Should().ContainSingle().Subject;
            WhyNotOffered(game, alice, way).Should().Contain("CR 118.6");
        });
    }

    /// <summary>
    /// <paramref name="attacker"/> attacks <paramref name="defender"/> and
    /// <paramref name="then"/> runs in the postcombat main phase, while an
    /// "until end of turn" permission still lasts (CR 514.2).
    /// </summary>
    private static async Task AttackThen(
        TestGame game, Player active, Permanent attacker, Player defender, Action then)
    {
        var looked = false;
        game.Script(active).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, defender)]));
        game.Script(active).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            then();
            looked = true;
            return new PriorityAction.PassAction();
        });
        game.Place(active, "Island", ZoneType.Library);

        await game.RunTurnAsync(active);

        looked.Should().BeTrue("the assertions ran");
    }

    [Fact]
    public async Task ACostIncrease_DoesNotMakeAnUnpayableCostPayable()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        game.Place(alice, "Thalia, Guardian of Thraben");
        Lands(game, alice, "Plains", 2);
        var bloom = Impulse(game, alice, "Lotus Bloom");

        // CR 118.6a — an unpayable cost that is increased stays unpayable.
        await AssertNoManaCostRefusal(game, alice, bloom);
    }

    [Fact]
    public async Task APrintedCostOfZero_IsPayable()
    {
        using var game = OnMyMainPhase();
        var thopter = Impulse(game, game.Alice, "Ornithopter");

        await AssertCastable(game, game.Alice, thopter);
    }

    [Fact]
    public async Task DauthiVoidwalker_CastsWithoutPaying_ACardWithNoManaCost()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var dauthi = (Permanent)game.Place(alice, "Dauthi Voidwalker");
        var bears = game.Place(bob, "Grizzly Bears");
        var livingEnd = game.Place(bob, "Living End", ZoneType.Hand);
        game.SetTurn(alice);
        using (game.Game.EnterScope()) Fx.DiscardCard(bob, livingEnd, wasCost: false);
        livingEnd.Zone.Should().Be(ZoneType.Exile, "Dauthi Voidwalker exiles it with a void counter");

        var voidAbility = dauthi.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(alice, voidAbility)).Should().BeTrue();
        await game.ResolveAsync();

        await AssertCastable(game, alice, livingEnd);
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Graveyard, "Living End resolved");
    }

    [Fact]
    public async Task Urza_PlaysWithoutPaying_ACardWithNoManaCost()
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var urza = (Permanent)game.Place(alice, "Urza, Lord High Artificer");
        Lands(game, alice, "Island", 5);
        var vision = game.Place(alice, "Ancestral Vision", ZoneType.Library);
        for (var i = 0; i < 3; i++) game.Place(bob, "Island", ZoneType.Library);
        game.SetTurn(alice);

        var exile = urza.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(alice, exile)).Should().BeTrue();
        await game.ResolveAsync();
        vision.Zone.Should().Be(ZoneType.Exile);

        game.Script(alice).QueueTargets([bob]);
        await AssertCastable(game, alice, vision);
        await game.ResolveAsync();
        bob.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    [Fact]
    public async Task ACardThatLeftExileAndCameBack_HasNoPermission()
    {
        using var game = OnMyMainPhase();
        var bloom = Impulse(game, game.Alice, "Lotus Bloom");

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(bloom, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(bloom, ZoneType.Graveyard, ZoneType.Exile);
        }

        // CR 400.7 — a new object: the permission was the old one's.
        bloom.Zone.Should().Be(ZoneType.Exile);
        Permitted(game, game.Alice, bloom).Should().BeEmpty();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AnOpponentWhoConcedes_TakesTheExiledCardAway()
    {
        using var game = OnMyMainPhase(carol: new());
        var (alice, bob) = (game.Alice, game.Bob);
        var livingEnd = Impulse(game, alice, "Living End", owner: bob);

        using (game.Game.EnterScope()) _ = game.Game.ConcedeWhenNextChecked(bob);
        game.CheckStateBasedActions();

        bob.HasLost.Should().BeTrue();
        Permitted(game, alice, livingEnd).Should().BeEmpty("CR 800.4a — Bob's cards left the game");
    }

    [Fact]
    public async Task BolasCitadel_PaysLife_ForACardWithNoManaCost()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        game.Place(alice, "Bolas's Citadel");
        var bloom = game.Place(alice, "Lotus Bloom", ZoneType.Library);

        // CR 118.6a — an alternative cost may be paid for an unpayable mana cost.
        var way = Permitted(game, alice, bloom).Should().ContainSingle(w => w.Cost != null).Subject;
        WhyNotOffered(game, alice, way).Should().BeNull();
        (await CastAsync(game, alice, way)).Should().BeTrue();

        bloom.Zone.Should().Be(ZoneType.Stack);
        alice.LifeTotal.Should().Be(20, "its mana value is 0");
    }

    /// <summary>CR 707.12 — "you may cast the copy" pays its costs; a copy of a
    /// card with no mana cost has none to pay.</summary>
    [Fact]
    public async Task ACopyCastPayingItsCosts_OfACardWithNoManaCost_IsRefused()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var original = game.Place(alice, "Ancestral Vision", ZoneType.Graveyard);
        var offered = new List<string?>();

        using (game.Game.EnterScope())
        {
            var copy = (Card)game.Game.CreateCard(alice, original.Name);
            copy.IsCardCopy = true;
            alice.Zones.Exile.AddCard(copy);
            offered.Add(new OfferDryRun(game.Context(alice), game.Services.Effects)
                .WhyNotCast(copy, null, null, byEffect: Majik.Core.Game.EffectCast.PayingItsCosts));
        }

        offered.Should().ContainSingle().Which.Should().Contain("CR 118.6");
        await Task.CompletedTask;
    }

    /// <summary>CR 715.4 — the creature face has its own mana cost, which the
    /// permission the adventure leaves charges.</summary>
    [Fact]
    public async Task AnAdventurer_IsCastFromExile_ForItsOwnManaCost()
    {
        using var game = OnMyMainPhase();
        var (alice, bob) = (game.Alice, game.Bob);
        Lands(game, alice, "Mountain", 5);
        var giant = game.Place(alice, "Bonecrusher Giant", ZoneType.Hand);
        var adventure = giant.AdventureSpec!;
        game.Script(alice).QueueTargets([bob]);
        (await game.ActAsync(alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new Majik.Core.Costs.AdventureAlternativeCost(adventure))))
            .Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Exile);

        var way = Permitted(game, alice, giant).Should().ContainSingle().Subject;
        way.Cost!.AlternativeManaCost.Should().Be(ManaCost.Parse("{2}{R}"));
        await AssertCastable(game, alice, giant);
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A copy of the game (the bot's search) has the same permission,
    /// with what it charges.</summary>
    [Fact]
    public async Task ACopyOfTheGame_StillChargesTheManaCostTheCardDoesNotHave()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var bloom = Impulse(game, alice, "Lotus Bloom");

        await CheckTheCopy();

        async Task CheckTheCopy()
        {
            using var copy = new GameCopy(game);

            (await copy.ActAsync(alice, new PriorityAction.CastSpell(copy.Of(bloom), [],
                AlternativeCost: new Majik.Core.Costs.ExileCastAlternativeCost("exile", ManaCost.Zero))))
                .Should().BeFalse("CR 118.6");
            copy.Of(bloom).Zone.Should().Be(ZoneType.Exile);
        }
    }

    /// <summary>CR 702.35c — a copy made while the madness window is open
    /// knows that the cost paid in it is the madness cost.</summary>
    [Fact]
    public async Task ACopyOfTheGame_KeepsTheMadnessWindow()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var rootwalla = game.Place(alice, "Blazing Rootwalla", ZoneType.Hand);
        using (game.Game.EnterScope()) Fx.DiscardCard(alice, rootwalla, wasCost: false);
        rootwalla.Zone.Should().Be(ZoneType.Exile);
        rootwalla.RuntimeExileCastIsMadness.Should().BeTrue();

        await CheckTheCopy();

        async Task CheckTheCopy()
        {
            using var copy = new GameCopy(game);
            var copied = copy.Of(rootwalla);

            copied.RuntimeExileCastIsMadness.Should().BeTrue();
            (await copy.ActAsync(alice, new PriorityAction.CastSpell(copied, [],
                AlternativeCost: new Majik.Core.Costs.ExileCastAlternativeCost("madness", ManaCost.Zero))))
                .Should().BeTrue();
            await copy.ResolveAsync();
            copied.Zone.Should().Be(ZoneType.Battlefield);
            copied.WasCastForMadnessCost.Should().BeTrue("CR 702.35c");
        }
    }
}
