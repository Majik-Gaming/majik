using Majik.Core.Game.Offering;
using System.Reflection;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #4946 guard — CR 601.3 / 305.1. A priority command is accepted only when the
/// prompt lists it (#4940), so a permission the legal actions do not read is one
/// no player can use. These fail when the engine gains a way to permit a play
/// from a zone and the offer does not read it.
/// </summary>
[Trait("Category", "Guard")]
public class PlayPermissionsAreOfferedTests
{
    /// <summary>One permission a card can be stamped with: where the card is,
    /// whose it is, and the stamp.</summary>
    private sealed record Stamp(string CardName, ZoneType Zone, bool Bobs, Action<Card, Player> Grant,
        (FlashbackOrigin Origin, string Mana)? Flashback = null);

    private static readonly Dictionary<string, Stamp> Stamps = new()
    {
        ["MayPlayFromGraveyard"] = new("Swamp", ZoneType.Graveyard, false,
            (card, _) => card.GrantPlayLandFromGraveyard()),
        ["RuntimeExileLandPlayAllowedPlayer"] = new("Swamp", ZoneType.Exile, true,
            (card, alice) => card.GrantRuntimeExileLandPlay(alice)),
        ["RuntimeGraveyardCastCost"] = new("Mind Stone", ZoneType.Graveyard, false,
            (card, _) => card.GrantRuntimeGraveyardCast()),
        ["RuntimeGraveyardNonOwnerCastAllowedCaster"] = new("Mind Stone", ZoneType.Graveyard, true,
            (card, alice) => card.GrantRuntimeGraveyardNonOwnerCast(alice)),
        ["RuntimeExileCastAllowedCaster"] = new("Mind Stone", ZoneType.Exile, true,
            (card, alice) => card.GrantRuntimeExileCast(alice, PermittedCastPrice.ItsManaCost)),
        ["RuntimeFlashbackChargesItsManaCost"] = new("Lightning Bolt", ZoneType.Graveyard, false,
            (card, _) => card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost)),
        [nameof(CastPermissions.OwnManaFlashbackUntilCleanup)] = new("Lightning Bolt", ZoneType.Graveyard, false,
            (card, alice) => card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost, alice.Game!.Services.TurnState.UntilCleanup),
            (FlashbackOrigin.TemporaryMana, "{R}")),
        [nameof(CastPermissions.FreeFlashbackUntilCleanup)] = new("Lightning Bolt", ZoneType.Graveyard, false,
            (card, alice) => card.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost, alice.Game!.Services.TurnState.UntilCleanup),
            (FlashbackOrigin.TemporaryFree, "{0}")),
        ["RuntimeEscapeExileCount"] = new("Lightning Bolt", ZoneType.Graveyard, false,
            (card, _) => card.GrantRuntimeEscape(exileCount: 1)),
    };

    /// <summary>Fields that are a term of one of the permissions above, and the
    /// one that is no permission to cast from another zone.</summary>
    private static readonly Dictionary<string, string> NotAPermissionOfItsOwn = new()
    {
        ["RuntimeExileCastCost"] = "the cost of RuntimeExileCastAllowedCaster",
        ["RuntimeExileCastChargesItsManaCost"] = "whether that cost is the card's mana cost (CR 118.6)",
        ["RuntimeExileCastSpendAsAnyColor"] = "how that cost may be paid",
        ["RuntimeExileCastNotAsInset"] = "a limit on that exile cast: an Adventure's own exile (CR 716.3d)",
        [nameof(CastPermissions.RuntimeExilePlayWindows)] = "deadlines on the existing exile cast and land play grants (CR 611.2a)",
        [nameof(CastPermissions.NextExilePlayWindow)] = "identifies separate deadlines on the same exiled object",
        ["RuntimeGraveyardNonOwnerCastCost"] = "the cost of RuntimeGraveyardNonOwnerCastAllowedCaster",
        ["RuntimeGraveyardNonOwnerCastAnyTypeMana"] = "how that cost may be paid",
        ["RuntimeFreeFlashback"] = "a free flashback, alone or beside the one at its mana cost (CR 702.34, 601.2b)",
        ["RuntimeMiracleCost"] = "a cost for a card in hand, in the window as it is drawn (CR 702.94a)",
    };

    [Fact]
    public void EveryPermissionACardCanCarry_IsListedHere()
    {
        var fields = typeof(CastPermissions).GetFields(BindingFlags.Instance | BindingFlags.Public).Select(f => f.Name);

        fields.Should().BeEquivalentTo(Stamps.Keys.Concat(NotAPermissionOfItsOwn.Keys),
            "a new permission on a card needs a case here showing the priority prompt lists it "
            + "(PlayPermissions), or a reason it is not one");
    }

    public static TheoryData<string, int> StampCases()
    {
        var cases = new TheoryData<string, int>();
        foreach (var (field, stamp) in Stamps)
        {
            cases.Add(field, 2);
            if (stamp.Flashback.HasValue) cases.Add(field, 4);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(StampCases))]
    public void APermissionStampedOnACard_IsOnThePriorityPrompt(string field, int seats)
    {
        var stamp = Stamps[field];
        var (legal, card, options) = Offer(stamp, seats);

        legal.PlayableLandIds.Concat(legal.CastableCardIds).Should().Contain(card.InstanceId);
        if (stamp.Flashback is { } expected)
        {
            var option = Assert.Single(options, option => option.Card == card);
            var price = Assert.IsType<FlashbackAlternativeCost>(option.Alternative);
            price.Origin.Should().Be(expected.Origin);
            price.AlternativeManaCost.Should().Be(ManaCost.Parse(expected.Mana));
        }
    }

    /// <summary>A standing permission for any zone is either listed by the
    /// offer, lands and spells alike, or refused as it is made.</summary>
    [Fact]
    public void AStandingPermission_ForAnyZone_IsListed_OrCannotBeMade()
    {
        var listed = new List<ZoneType>();
        foreach (var zone in Enum.GetValues<ZoneType>())
        {
            using var game = new TestGame();
            var permission = new ZonePlayPermission { From = zone, Lands = static _ => true, Spells = static _ => true };
            try
            {
                ZonePlayPermissions.Add(new object(), game.Alice, permission);
            }
            catch (NotSupportedException)
            {
                continue;
            }
            game.AddMana(game.Alice, "5");

            // The library permits its top card only, so one card at a time.
            var land = game.Place(game.Alice, "Swamp", zone);
            Legal(game).PlayableLandIds.Should().Contain(land.InstanceId, $"a land may be played from {zone}");
            game.Services.Zones.MoveCardTo(land, ZoneType.Exile);

            var spell = game.Place(game.Alice, "Mind Stone", zone);
            Legal(game).CastableCardIds.Should().Contain(spell.InstanceId, $"a spell may be cast from {zone}");
            listed.Add(zone);
        }

        listed.Should().BeEquivalentTo([ZoneType.Library, ZoneType.Graveyard]);
    }

    /// <summary>The alternative costs that cast a card from outside the hand.
    /// Each is one the priority prompt offers.</summary>
    private static readonly Type[] OfferedFromOutsideTheHand =
    [
        typeof(FlashbackAlternativeCost), typeof(EscapeAlternativeCost), typeof(ExileCastAlternativeCost),
        typeof(PayLifeEqualToManaValueAlternativeCost), typeof(HarmonizeAlternativeCost), typeof(MayhemAlternativeCost),
    ];

    private static readonly Dictionary<Type, string> NotACastFromAnotherZoneAtPriority = new[]
    {
        typeof(AdventureAlternativeCost), typeof(BlitzAlternativeCost), typeof(BounceLandPitchAlternativeCost),
        typeof(DiscardedThisTurnAlternativeCost), typeof(EnergyAlternativeCost), typeof(EvokeAlternativeCost),
        typeof(ExileColoredCardAlternativeCost), typeof(ExileTwoColoredCardsAlternativeCost),
        typeof(FlashAlternativeCost), typeof(FuseAlternativeCost), typeof(MiracleAlternativeCost),
        typeof(OverloadAlternativeCost), typeof(PayLifeIfControlSwampAlternativeCost),
        typeof(PayManaIfThirteenCreaturesAlternativeCost),
        typeof(PitchAlternativeCost), typeof(PitchAndDiscardAlternativeCost), typeof(PrintedAlternativeCost),
        typeof(SpectacleAlternativeCost), typeof(SplitCardCastCost),
        typeof(SurgeAlternativeCost), typeof(SuspendAlternativeCost), typeof(ExileGreenMVXAlternativeCost),
        typeof(PrintedAlternativeCostWithX), typeof(SacrificeNontokenBlueCreatureAlternativeCost),
        typeof(SacrificeNontokenGreenCreatureAlternativeCost), typeof(SacrificeNontokenRedCreatureAlternativeCost),
        typeof(SacrificeTwoLandsAlternativeCost),
    }.ToDictionary(t => t, _ => "a way to cast a card from the hand")
        .Concat(new Dictionary<Type, string>
        {
            [typeof(CastConvertedCost)] = "chooses the converted face for a cast that already has permission",
            [typeof(RoomDoorCastCost)] = "chooses a door for a cast that already has permission",
            [typeof(FaceDownCastCost)] = "chooses the face-down spell for a cast from the hand or one that already has permission",
            [typeof(CastFromExileAlternativeCost)] = "a cast made while an effect resolves",
            [typeof(CastTransformedCost)] = "a cast made while an effect resolves (a defeated Siege)",
            [typeof(MadnessAlternativeCost)] = "madness is offered as an exile cast permission",
            [typeof(GraveyardCastAlternativeCost)] = "carries legacy graveyard payments and the terms of an unpriced permission",
            [typeof(GraveyardNonOwnerCastAlternativeCost)] = "represents the former price object for a non-owner graveyard grant",
            [typeof(ConvokeAlternativeCost)] = "a way to pay, not a place to cast from",
            [typeof(DelveAlternativeCost)] = "a way to pay, not a place to cast from",
            [typeof(Majik.Core.Players.Agents.ImproviseAlternativeCost)] = "a way to pay, not a place to cast from",
        })
        .ToDictionary(p => p.Key, p => p.Value);

    [Fact]
    public void EveryAlternativeCost_SaysWhetherItCastsFromAnotherZone()
    {
        var costs = typeof(IAlternativeCost).Assembly.GetTypes()
            .Where(t => !t.IsInterface && !t.IsAbstract && typeof(IAlternativeCost).IsAssignableFrom(t));

        costs.Should().BeEquivalentTo(OfferedFromOutsideTheHand.Concat(NotACastFromAnotherZoneAtPriority.Keys),
            "a new alternative cost that casts from another zone must be offered (CastOptions)");
    }

    [Fact]
    public void TheCostsListedAsOfferedFromOutsideTheHand_AreTheOnesOffered()
    {
        var offered = Stamps.Values.SelectMany(stamp =>
        {
            var (_, card, options) = Offer(stamp);
            return options.Where(o => o.Card == card).Select(o => o.Alternative?.GetType());
        }).ToList();

        using var game = new TestGame();
        var free = game.Place(game.Alice, "Mind Stone", ZoneType.Exile);
        free.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        game.Place(game.Alice, "Bolas's Citadel");
        game.Place(game.Alice, "Mind Stone", ZoneType.Library);
        offered.AddRange(PriorityLegalActions.BuildWithOptions(game.Context(game.Alice)).CastOptions
            .Select(o => o.Alternative?.GetType()));

        // CR 702.180a: harmonize is the card's own permission to be cast from the graveyard.
        using var graveyard = new TestGame();
        graveyard.Place(graveyard.Alice, "Wild Ride", ZoneType.Graveyard);
        graveyard.Place(graveyard.Alice, "Hill Giant");
        var mayhem = graveyard.Place(graveyard.Alice, "Raging Goblinoids", ZoneType.Hand);
        Majik.Core.Primitives.Fx.DiscardCard(graveyard.Alice, mayhem, wasCost: false);
        graveyard.AddMana(graveyard.Alice, "{R}{R}{R}{R}{R}{R}");
        offered.AddRange(PriorityLegalActions.BuildWithOptions(graveyard.Context(graveyard.Alice)).CastOptions
            .Select(o => o.Alternative?.GetType()));

        offered.OfType<Type>().Distinct().Should().BeEquivalentTo(OfferedFromOutsideTheHand);
    }

    /// <summary>The engine's one gate is the use of a standing permission. A
    /// gate of a card's own would be a permission nothing offers.</summary>
    [Fact]
    public void NoCardHasAGraveyardCastGateOfItsOwn()
    {
        var gates = typeof(IGraveyardCastGate).Assembly.GetTypes()
            .Where(t => !t.IsInterface && typeof(IGraveyardCastGate).IsAssignableFrom(t));

        gates.Should().OnlyContain(t => t.DeclaringType == typeof(PlayPermissions),
            "register a ZonePlayPermission instead");
    }

    /// <summary>A permission releases no card: in a player's game a card the
    /// engine refuses stays refused wherever it is permitted from.</summary>
    [Fact]
    public void APlayersGame_DoesNotOfferAPermittedCardTheEngineRefuses()
    {
        using var game = new TestGame(playersGame: true);
        game.AddMana(game.Alice, "WBWB");
        game.Place(game.Alice, "Crucible of Worlds");
        var land = game.Place(game.Alice, "Bazaar of Baghdad", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Lurrus of the Dream-Den", ZoneType.Graveyard);
        spell.GrantRuntimeGraveyardCast();
        CardImplementation.IsLandPlayable(land, out _).Should().BeFalse("the case needs a refused land");
        CardImplementation.IsFacePlayable(spell, backFace: false, out _).Should().BeFalse("and a refused spell");

        var legal = Legal(game);

        legal.PlayableLandIds.Should().NotContain(land.InstanceId);
        legal.CastableCardIds.Should().NotContain(spell.InstanceId);
    }

    /// <summary>The auto-pass gate reads <see cref="PriorityKinds"/>: a window
    /// whose only play is from outside the hand is not a dead one.</summary>
    [Fact]
    public void ALandFromTheGraveyard_IsNotADeadWindow()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp", ZoneType.Graveyard);
        PriorityKinds.IsPassOnly(PriorityKinds.Build(game.Context(game.Alice))).Should().BeTrue("nothing permits it");

        game.Place(game.Alice, "Crucible of Worlds");

        PriorityKinds.Build(game.Context(game.Alice)).Should().Contain(typeof(PlayLandCommand));
    }

    [Fact]
    public void ACastFromTheTopOfTheLibrary_IsNotADeadWindow()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Mind Stone", ZoneType.Library);
        game.Place(game.Alice, "Mystic Forge");

        PriorityKinds.Build(game.Context(game.Alice)).Should().Contain(typeof(CastSpellCommand));
    }

    private static LegalActionsDto Legal(TestGame game) =>
        PriorityLegalActions.Build(game.Context(game.Alice));

    /// <summary>The stamp on its card, and what Alice's main-phase prompt
    /// offers.</summary>
    private static (LegalActionsDto Legal, Card Card, IReadOnlyList<CastOption> Options) Offer(Stamp stamp, int seats = 2)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.AddMana(game.Alice, "5RRR");
        var card = game.Place(stamp.Bobs ? game.Bob : game.Alice, stamp.CardName, stamp.Zone);
        stamp.Grant(card, game.Alice);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard); // what an escape cost exiles

        var (legal, options) = PriorityLegalActions.BuildWithOptions(game.Context(game.Alice));
        return (legal, card, options);
    }
}
