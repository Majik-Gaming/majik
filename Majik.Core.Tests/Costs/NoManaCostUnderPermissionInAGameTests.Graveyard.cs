using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5857 — CR 118.6 from a graveyard: a cost "equal to its mana cost" (a given
/// flashback or escape) and a permission to cast a card from a graveyard can't
/// be paid for a card with no mana cost. A grant "without paying its mana cost"
/// can (CR 118.6a).
/// </summary>
public sealed partial class NoManaCostUnderPermissionInAGameTests
{
    /// <summary>The ways the offer is built from for <paramref name="card"/>,
    /// wherever it is and whatever gives them.</summary>
    private static List<CastOption> Ways(TestGame game, Player player, ICard card)
    {
        var context = game.Context(player);
        using var scope = game.Game.EnterScope();
        return [.. CastOptions.Candidates(player, context).Where(o => ReferenceEquals(o.Card, card))];
    }

    private static string? WhyNotOffered(TestGame game, Player player, CastOption way)
    {
        var context = game.Context(player);
        using var scope = game.Game.EnterScope();
        return new OfferDryRun(context, game.Services.Effects).WhyNotCast(way.Card, way.Alternative, way.Additional);
    }

    private static Task<bool> CastAsync(TestGame game, Player player, CastOption way) =>
        game.ActAsync(player, new PriorityAction.CastSpell((Card)way.Card, [], AlternativeCost: way.Alternative));

    /// <summary>
    /// The way the effect gives, <paramref name="given"/>, is refused for the
    /// reason CR 118.6 gives, the offer lists no way, and the card stays.
    /// </summary>
    private static async Task AssertRefusedInGraveyard(
        TestGame game, Player caster, Card card, IAlternativeCost given)
    {
        var context = game.Context(caster);
        using (game.Game.EnterScope())
        {
            new OfferDryRun(context, game.Services.Effects).WhyNotCast(card, given, null)
                .Should().Contain("CR 118.6");
        }

        foreach (var way in Ways(game, caster, card))
        {
            WhyNotOffered(game, caster, way).Should().NotBeNull("{0} has no mana cost", card.Name);
        }

        (await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost: given)))
            .Should().BeFalse("a card with no mana cost can't be cast for it");

        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    private static FlashbackAlternativeCost Flashback(Card card) => new(card.ManaCostValue);

    private static EscapeAlternativeCost Escape(Card card) => new(card.ManaCostValue, 3, card);

    private static GraveyardCastAlternativeCost FromTheGraveyard(Card card) =>
        new($"Cast {card.Name} from your graveyard", card.ManaCostValue);

    private static async Task AssertCastFromGraveyard(TestGame game, Player caster, Card card)
    {
        var way = Ways(game, caster, card).Should().ContainSingle().Subject;
        WhyNotOffered(game, caster, way).Should().BeNull();

        (await CastAsync(game, caster, way)).Should().BeTrue();

        card.Zone.Should().Be(ZoneType.Stack);
        await game.ResolveAsync();
    }

    /// <summary><paramref name="name"/> enters and its ability targets <paramref name="target"/>.</summary>
    private static async Task EnterTargeting(TestGame game, Player player, string name, Card target)
    {
        game.Script(player).QueueYesNo(true);
        game.Script(player).QueueTargets([target]);
        game.Enter(player, name);
        await game.ResolveAsync();
    }

    // ── Flashback "equal to its mana cost" (CR 702.34a) ──────────────────

    [Theory]
    [InlineData("Snapcaster Mage", "Living End")]
    [InlineData("Snapcaster Mage", "Ancestral Vision")]
    [InlineData("Slickshot Lockpicker", "Living End")]
    public async Task FlashbackGivenAtTheManaCost_DoesNotCastACardWithNoManaCost(string giver, string name)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 3);
        var card = game.Place(alice, name, ZoneType.Graveyard);

        await EnterTargeting(game, alice, giver, card);

        await AssertRefusedInGraveyard(game, alice, card, Flashback(card));
        alice.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(land => !land.IsTapped);
    }

    [Fact]
    public async Task TheCardFlashback_DoesNotCastACardWithNoManaCost()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 2);
        var vision = game.Place(alice, "Ancestral Vision", ZoneType.Graveyard);
        var flashback = game.Place(alice, "Flashback", ZoneType.Hand);

        (await game.CastAsync(alice, flashback, vision)).Should().BeTrue();
        await game.ResolveAsync();

        await AssertRefusedInGraveyard(game, alice, vision, Flashback(vision));
    }

    [Fact]
    public async Task PastInFlames_CastsForTheirManaCost_OnlyTheCardsThatHaveOne()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 1);
        var livingEnd = game.Place(alice, "Living End", ZoneType.Graveyard);
        var vision = game.Place(alice, "Ancestral Vision", ZoneType.Graveyard);
        var bolt = game.Place(alice, "Lightning Bolt", ZoneType.Graveyard);
        var past = game.Place(alice, "Past in Flames", ZoneType.Hand);
        // It has no spell definition yet (#4076): its resolution is pushed.
        game.PushSpell(alice, past, [.. PastInFlamesFactory.BuildResolveEffect(alice)]);
        await game.ResolveAsync();

        await AssertRefusedInGraveyard(game, alice, livingEnd, Flashback(livingEnd));
        await AssertRefusedInGraveyard(game, alice, vision, Flashback(vision));
        game.Script(alice).QueueTargets([game.Bob]);
        await AssertCastFromGraveyard(game, alice, bolt);
        game.Bob.LifeTotal.Should().Be(17);
        bolt.Zone.Should().Be(ZoneType.Exile, "CR 702.34a");
    }

    // ── Escape whose cost is the mana cost (CR 702.138a) ─────────────────

    [Theory]
    [InlineData("Living End")]
    [InlineData("Lotus Bloom")]
    public async Task UnderworldBreach_DoesNotEscapeACardWithNoManaCost(string name)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 2);
        var card = game.Place(alice, name, ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(alice, "Island", ZoneType.Graveyard);
        var bolt = game.Place(alice, "Lightning Bolt", ZoneType.Graveyard);

        game.Place(alice, "Underworld Breach");
        // Its entry stamp is not wired in a game yet (#4796): the grant it makes is applied.
        using (game.Game.EnterScope()) UnderworldBreachFactory.ApplyGraveyardGrants(alice);

        await AssertRefusedInGraveyard(game, alice, card, Escape(card));
        alice.Zones.Graveyard.GetCards().Should().HaveCount(5, "nothing was exiled to pay");
        Ways(game, alice, bolt).Should().ContainSingle().Which.Should()
            .Match<CastOption>(way => WhyNotOffered(game, alice, way) == null, "Bolt has a mana cost");
    }

    // ── "You may cast that card from your graveyard" (CR 601.3) ──────────

    [Theory]
    [InlineData("Lotus Bloom")]
    [InlineData("Mox Tantalite")]
    public async Task Emry_DoesNotLetACardWithNoManaCostBeCast(string name)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var emry = game.Place(alice, "Emry, Lurker of the Loch");
        var card = game.Place(alice, name, ZoneType.Graveyard);

        (await game.ActivateAsync(alice, emry.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        await AssertRefusedInGraveyard(game, alice, card, FromTheGraveyard(card));
    }

    [Fact]
    public async Task AStandingPermission_CastsOnlyTheCardsThatHaveAManaCost()
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Island", 2);
        game.Place(alice, "Lurrus of the Dream-Den");
        var bloom = game.Place(alice, "Lotus Bloom", ZoneType.Graveyard);
        var stone = game.Place(alice, "Mind Stone", ZoneType.Graveyard);

        await AssertRefusedInGraveyard(game, alice, bloom, FromTheGraveyard(bloom));
        await AssertCastFromGraveyard(game, alice, stone);
        stone.Zone.Should().Be(ZoneType.Battlefield, "the refusal used up nothing");
    }

    // ── A graveyard the player does not own (Tinybones) ──────────────────

    [Fact]
    public async Task Tinybones_DoesNotLetItsControllerCastAnOpponentsCardWithNoManaCost()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var tinybones = (Permanent)game.Place(alice, "Tinybones, the Pickpocket");
        Lands(game, alice, "Swamp", 2);
        var bloom = game.Place(bob, "Lotus Bloom", ZoneType.Graveyard);
        var stone = game.Place(bob, "Mind Stone", ZoneType.Graveyard);
        var looked = false;
        game.Script(alice).QueueYesNo(true);

        await AttackThen(game, alice, tinybones, bob, () =>
        {
            var bloomWay = Ways(game, alice, bloom).Should().ContainSingle().Subject;
            WhyNotOffered(game, alice, bloomWay).Should().Contain("CR 118.6");
            var stoneWay = Ways(game, alice, stone).Should().ContainSingle().Subject;
            WhyNotOffered(game, alice, stoneWay).Should().BeNull("mana of any type pays {2}");
            foreach (var other in new[] { bob, carol })
            {
                Ways(game, other, bloom).Should().BeEmpty("the permission is Alice's");
                Ways(game, other, stone).Should().BeEmpty();
            }

            looked = true;
        });

        looked.Should().BeTrue();
    }

    // ── "Without paying its mana cost" (CR 118.6a, 118.9) ────────────────

    [Theory]
    [InlineData("Goblin Dark-Dwellers", "Living End")]
    [InlineData("Daring Waverider", "Ancestral Vision")]
    public async Task AFreeGrant_CastsACardWithNoManaCost(string giver, string name)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(alice, "Island", ZoneType.Library);
        var card = game.Place(alice, name, ZoneType.Graveyard);

        await EnterTargeting(game, alice, giver, card);

        // Ancestral Vision targets a player.
        if (name == "Ancestral Vision") game.Script(alice).QueueTargets([alice]);
        await AssertCastFromGraveyard(game, alice, card);
        card.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 702.34, 601.2b — a flashback at the mana cost and a free one
    /// are two flashbacks; neither takes the other away, in either order.</summary>
    [Theory]
    [InlineData("Goblin Dark-Dwellers", "Snapcaster Mage")]
    [InlineData("Snapcaster Mage", "Goblin Dark-Dwellers")]
    public async Task TwoFlashbacksGiven_TheFreeOneCastsACardWithNoManaCost(string first, string second)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var livingEnd = game.Place(alice, "Living End", ZoneType.Graveyard);

        await EnterTargeting(game, alice, first, livingEnd);
        await EnterTargeting(game, alice, second, livingEnd);

        await AssertCastFromGraveyard(game, alice, livingEnd);
    }

    /// <summary>CR 702.34, 601.2b — a card with a mana cost given both
    /// flashbacks is offered both, and its caster chooses: here the free one.</summary>
    [Theory]
    [InlineData("Goblin Dark-Dwellers", "Snapcaster Mage")]
    [InlineData("Snapcaster Mage", "Goblin Dark-Dwellers")]
    public async Task TwoFlashbacksGiven_TheCasterChoosesWhichToUse(string first, string second)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        Lands(game, alice, "Mountain", 1);
        var bolt = game.Place(alice, "Lightning Bolt", ZoneType.Graveyard);

        await EnterTargeting(game, alice, first, bolt);
        await EnterTargeting(game, alice, second, bolt);

        var ways = Ways(game, alice, bolt);
        ways.Select(w => w.Alternative!.AlternativeManaCost.ToString())
            .Should().BeEquivalentTo([bolt.ManaCostValue.ToString(), Majik.Core.ValueObjects.ManaCost.Zero.ToString()]);
        foreach (var way in ways) WhyNotOffered(game, alice, way).Should().BeNull();

        var free = ways.Single(w => w.Id == CastOptions.GrantedFreeFlashbackId);
        var life = game.Bob.LifeTotal;
        game.Script(alice).QueueTargets([game.Bob]);
        (await CastAsync(game, alice, free)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - 3);
        bolt.Zone.Should().Be(ZoneType.Exile, "flashback exiles it (CR 702.34a)");
        alice.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(land => !land.IsTapped);
    }

    // ── A copy of the game (the bot's search) ────────────────────────────

    [Theory]
    [InlineData("Snapcaster Mage", false)]
    [InlineData("Goblin Dark-Dwellers", true)]
    public async Task ACopyOfTheGame_KeepsWhatTheGrantCharges(string giver, bool castable)
    {
        using var game = OnMyMainPhase();
        var alice = game.Alice;
        var livingEnd = game.Place(alice, "Living End", ZoneType.Graveyard);
        await EnterTargeting(game, alice, giver, livingEnd);
        var way = Ways(game, alice, livingEnd).Should().ContainSingle().Subject;

        await CheckTheCopy();

        async Task CheckTheCopy()
        {
            using var copy = new GameCopy(game);

            (await copy.ActAsync(alice, new PriorityAction.CastSpell(copy.Of(livingEnd), [],
                AlternativeCost: way.Alternative))).Should().Be(castable);
        }
    }
}
