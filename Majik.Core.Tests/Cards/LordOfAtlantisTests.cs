using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;
using Majik.TestSupport;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// Tests for <see cref="LordOfAtlantisFactory"/>: its identity and dispatch, that it buffs its own and the
/// opponent's Merfolk (allPlayers) but not itself or other creatures, gives them islandwalk, and stops when it
/// leaves. Master of the Pearl Trident, whose bonus is for its controller's Merfolk only, is in
/// ReplacedPermanentsInAGameTests.
/// </summary>
public class LordOfAtlantisTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // ─── Lord of Atlantis identity ───────────────────────────────────────────

    [Fact]
    public void LordOfAtlantis_Identity()
    {
        var lord = LordOfAtlantisFactory.Create(_alice);

        lord.Name.Should().Be("Lord of Atlantis");
        lord.ManaCost.Should().Be("{U}{U}");
        lord.HasType(CardType.Creature).Should().BeTrue();
        lord.HasSubtype(CardSubtype.Merfolk).Should().BeTrue();
        lord.BasePower.Should().Be(2);
        lord.BaseToughness.Should().Be(2);
        lord.Owner.Should().BeSameAs(_alice);
        lord.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void LordOfAtlantis_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Lord of Atlantis", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Lord of Atlantis");
        card.HasSubtype(CardSubtype.Merfolk).Should().BeTrue();
    }

    // ─── Lord of Atlantis static effect ─────────────────────────────────────

    [Fact]
    public void LordOfAtlantis_BuffsOwnMerfolk_Plus1Plus1AndIslandwalk()
    {
        var svc = _game.Services.Effects;

        var aliceMerfolk = MakeMerfolk("Silvergill Adept", _alice, svc);
        var lord = LordOfAtlantisFactory.Create(_alice, svc);
        _game.Place(_alice, lord);
        lord.ActiveEffects = svc;

        aliceMerfolk.GetPower().Should().Be(2,
            "Alice's Merfolk gets +1/+1 from Lord of Atlantis (1 base + 1).");
        aliceMerfolk.GetToughness().Should().Be(2);
        HasIslandwalk(aliceMerfolk).Should().BeTrue(
            "Lord of Atlantis grants Islandwalk to other Merfolk.");
    }

    [Fact]
    public void LordOfAtlantis_IsSymmetric_BuffsOpponentMerfolk()
    {
        // Lord of Atlantis says "Other Merfolk" — no "you control" qualifier,
        // so it's symmetric (allPlayers: true). Opponents' Merfolk also benefit.
        var svc = _game.Services.Effects;

        var bobMerfolk = MakeMerfolk("Merrow Reejerey", _bob, svc);
        var lord = LordOfAtlantisFactory.Create(_alice, svc);
        _game.Place(_alice, lord);
        lord.ActiveEffects = svc;

        bobMerfolk.GetPower().Should().Be(2,
            "Lord of Atlantis is symmetric — Bob's Merfolk also gets +1/+1.");
        bobMerfolk.GetToughness().Should().Be(2);
        HasIslandwalk(bobMerfolk).Should().BeTrue(
            "Lord of Atlantis grants Islandwalk even to opponent's Merfolk.");
    }

    [Fact]
    public void LordOfAtlantis_DoesNotSelfBuff()
    {
        var svc = _game.Services.Effects;

        var lord = LordOfAtlantisFactory.Create(_alice, svc);
        _game.Place(_alice, lord);
        lord.ActiveEffects = svc;

        lord.GetPower().Should().Be(2, "Lord of Atlantis says 'Other' — no self-buff.");
        lord.GetToughness().Should().Be(2);
    }

    [Fact]
    public void LordOfAtlantis_DoesNotBuff_NonMerfolk()
    {
        var svc = _game.Services.Effects;

        var bear = MakeCreature("Grizzly Bears", _alice, power: 2, toughness: 2, CardSubtype.Bear, svc);
        var lord = LordOfAtlantisFactory.Create(_alice, svc);
        _game.Place(_alice, lord);
        lord.ActiveEffects = svc;

        bear.GetPower().Should().Be(2, "Lord of Atlantis only buffs Merfolk.");
        bear.GetToughness().Should().Be(2);
        HasIslandwalk(bear).Should().BeFalse("non-Merfolk don't get Islandwalk.");
    }

    [Fact]
    public void LordOfAtlantis_LTB_LiftsBonus()
    {
        var svc = _game.Services.Effects;

        var aliceMerfolk = MakeMerfolk("Silvergill Adept", _alice, svc);
        var lord = LordOfAtlantisFactory.Create(_alice, svc);
        _game.Place(_alice, lord);
        lord.ActiveEffects = svc;

        aliceMerfolk.GetPower().Should().Be(2);

        _game.Services.Zones.MoveCard(lord, ZoneType.Battlefield, ZoneType.Graveyard);

        aliceMerfolk.GetPower().Should().Be(1, "bonus lifts when Lord leaves the battlefield.");
        aliceMerfolk.GetToughness().Should().Be(1);
        HasIslandwalk(aliceMerfolk).Should().BeFalse(
            "Islandwalk grant lifts when Lord leaves the battlefield.");
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────

    private Creature MakeMerfolk(string name, Player controller, ContinuousEffectsService svc)
        => MakeCreature(name, controller, power: 1, toughness: 1, CardSubtype.Merfolk, svc);

    private Creature MakeCreature(
        string name,
        Player controller,
        int power,
        int toughness,
        CardSubtype subtype,
        ContinuousEffectsService svc)
    {
        var c = _game.Place(controller, new Creature(name, "U", power, toughness, subtypes: new[] { subtype })
        {
            Owner = controller,
            Controller = controller,
            ActiveEffects = svc,
        });
        return c;
    }

    /// <summary>
    /// Read Islandwalk from the creature's effective characteristics
    /// (applying all continuous effects on the service it's registered with).
    /// </summary>
    private static bool HasIslandwalk(Creature c)
    {
        var chars = c.ActiveEffects?.Compute(c);
        if (chars is null)
        {
            // No effects service — read from raw keyword abilities
            return c.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>()
                .Any(k => k.Keyword == "Islandwalk");
        }
        return chars.Keywords.Contains("Islandwalk");
    }
}
