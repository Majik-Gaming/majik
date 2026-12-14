using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="EnduringVitalityFactory"/>.
///
/// Enduring Vitality (Duskmourn: House of Horror, {1}{G}{G}). Enchantment
/// Creature — Elk Glimmer 3/3. Oracle text (verified against Scryfall):
///   "Vigilance
///    Creatures you control have "{T}: Add one mana of any color."
///    When Enduring Vitality dies, if it was a creature, return it to the
///    battlefield under its owner's control. It's an enchantment. (It's not a
///    creature.)"
///
/// Covers:
/// - Identity ({1}{G}{G} Enchantment Creature — Elk Glimmer, 3/3, mono-G).
/// - Vigilance keyword marker (CR 702.21).
/// - Group mana-grant: creatures the controller controls (including Enduring
///   Vitality itself) gain "{T}: Add one mana of any color" (CR 613.1f),
///   not the opponent's creatures, and the grant is revoked when Enduring
///   Vitality leaves play (CR 611.2c).
/// - Dies → return-to-battlefield + Layer-4 type-strip (CR 603.6c / 701.20 /
///   613.1d): after the return the card is an enchantment but no longer a
///   creature; a subsequent death does not re-return it.
/// </summary>
[Trait("Color", "G")]
public class EnduringVitalityFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private ContinuousEffectsService _effects => _game.Services.Effects;

    /// <summary>The card as a deck builds it, entering the battlefield.</summary>
    private Creature EnterVitality() => (Creature)_game.Enter(_alice, EnduringVitalityFactory.CardName);

    /// <summary>The layer pass puts a grant's abilities on its bearers (CR 613.1f);
    /// in a game one runs before anyone has priority, here it is asked for.</summary>
    private int ManaAbilities(Permanent permanent)
    {
        _effects.Compute(permanent);
        return permanent.Abilities.OfType<IManaAbility>().Count();
    }

    private static bool ProducesColor(IManaAbility a, char wubrg)
    {
        var m = a.ManaGenerated;
        return wubrg switch
        {
            'W' => m.White == 1,
            'U' => m.Blue == 1,
            'B' => m.Black == 1,
            'R' => m.Red == 1,
            'G' => m.Green == 1,
            _ => false,
        };
    }

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void EnduringVitality_Identity()
    {
        var c = EnduringVitalityFactory.Create(_alice);

        c.Name.Should().Be("Enduring Vitality");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.HasSubtype(CardSubtype.Elk).Should().BeTrue();
        c.HasSubtype(CardSubtype.Glimmer).Should().BeTrue();
        c.BasePower.Should().Be(3);
        c.BaseToughness.Should().Be(3);
        c.ManaCost.Should().Be("{1}{G}{G}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void EnduringVitality_IsMonoGreen()
    {
        var c = EnduringVitalityFactory.Create(_alice);

        var colors = CardColors.GetColors(c);
        colors.Should().Contain(ManaColor.Green);
        colors.Should().HaveCount(1);
    }

    // -----------------------------------------------------------------------
    // Vigilance
    // -----------------------------------------------------------------------

    [Fact]
    public void EnduringVitality_HasVigilance()
    {
        var c = EnduringVitalityFactory.Create(_alice);

        c.Abilities.OfType<KeywordAbility>()
            .Any(k => string.Equals(k.Keyword, "Vigilance", StringComparison.OrdinalIgnoreCase))
            .Should().BeTrue("CR 702.21 — Vigilance");
    }

    // -----------------------------------------------------------------------
    // "Creatures you control have '{T}: Add one mana of any color.'"
    // -----------------------------------------------------------------------

    private Creature Bear(Player owner)
    {
        var bear = new Creature("Bear", "{1}{G}", 2, 2);
        bear.ChangeOwner(owner);
        bear.ChangeController(owner);
        return _game.Enter(owner, bear);
    }

    [Fact]
    public void GroupGrant_CreatureYouControl_TapsForAnyColor()
    {
        var bear = Bear(_alice);
        EnterVitality();

        _effects.Compute(bear);
        var abilities = bear.Abilities.OfType<IManaAbility>().ToList();
        abilities.Should().HaveCount(5, "CR 605.1a — 'any color' = five single-colour mana abilities");
        foreach (var color in "WUBRG")
            abilities.Should().Contain(a => ProducesColor(a, color),
                $"the bear should tap for {color} (CR 613.1f)");
    }

    [Fact]
    public void GroupGrant_AppliesToSelf()
    {
        var vitality = EnterVitality();

        ManaAbilities(vitality).Should().Be(5,
            "Enduring Vitality is itself a creature you control, so it gains the granted any-colour mana ability");
    }

    [Fact]
    public void GroupGrant_DoesNotApplyToOpponentsCreatures()
    {
        var bobBear = Bear(_bob);
        EnterVitality();

        ManaAbilities(bobBear).Should().Be(0, "the grant scope is 'creatures YOU control' (CR 109.5)");
    }

    [Fact]
    public void GroupGrant_RevokedWhenVitalityLeavesPlay()
    {
        var bear = Bear(_alice);
        var vitality = EnterVitality();
        ManaAbilities(bear).Should().Be(5);

        // Enduring Vitality leaves the battlefield — the grant ends (CR 611.3a).
        _game.Leave(vitality, ZoneType.Exile);

        ManaAbilities(bear).Should().Be(0, "once the source leaves play the granted ability is lost");
    }

    // -----------------------------------------------------------------------
    // Dies → return as a (non-creature) enchantment
    // -----------------------------------------------------------------------

    [Fact]
    public async Task DiesTrigger_ReturnsToBattlefield_UnderOwnersControl_AsAnEnchantmentNotACreature()
    {
        var vitality = EnterVitality();

        _game.Leave(vitality, ZoneType.Graveyard);
        await _game.ResolveAsync();

        vitality.Zone.Should().Be(ZoneType.Battlefield, "it returns to the battlefield (CR 603.10a)");
        _alice.Zones.Battlefield.GetCards().Should().Contain(vitality);
        vitality.Controller.Should().BeSameAs(_alice, "under its owner's control");
        // CR 613.1d — after the return its layered characteristics lose the
        // Creature type but keep the printed Enchantment type.
        var chars = _effects.Compute((Permanent)vitality);
        chars.Types.Should().NotContain(CardType.Creature,
            "after returning, it's an enchantment, not a creature (CR 613.1d)");
        chars.Types.Should().Contain(CardType.Enchantment,
            "the printed Enchantment type is preserved (the strip is creature-only)");
    }

    [Fact]
    public async Task DiesTrigger_OnlyReturnsOnce_SecondDeathDoesNotReturn()
    {
        var card = EnterVitality();

        // First death: it was a creature, so it returns.
        _game.Leave(card, ZoneType.Graveyard);
        await _game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);

        // Second death, as a non-creature enchantment: the intervening if fails.
        _game.Leave(card, ZoneType.Graveyard);
        await _game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard,
            "once it has returned as a non-creature enchantment, dying again does not re-return it");
    }
}
