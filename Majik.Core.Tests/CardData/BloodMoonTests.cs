using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>Blood Moon sets only nonbasic lands to Mountain and restores their abilities when it leaves (CR 305.7).</summary>
public class BloodMoonTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Majik.Core.Effects.ContinuousEffectsService _effects => _game.Services.Effects;
    private Majik.Core.Services.ZoneService _zones => _game.Services.Zones;

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void BloodMoon_IsEnchantmentNamedBloodMoon_AtCost2R()
    {
        var bm = (Enchantment)_game.Game.CreateCard(_alice, "Blood Moon");

        bm.Name.Should().Be("Blood Moon");
        bm.HasType(CardType.Enchantment).Should().BeTrue();
        bm.ManaCost.Should().Be("{2}{R}");
        bm.Owner.Should().BeSameAs(_alice);
        bm.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_BloodMoon()
    {
        var bm = NamedCardFactory.Create("Blood Moon", _alice);

        bm.Should().BeOfType<Enchantment>();
        bm.Name.Should().Be("Blood Moon");
        bm.ManaCost.Should().Be("{2}{R}");
    }

    // -----------------------------------------------------------------------
    // End-to-end: Blood Moon retypes nonbasic lands → tap for {R}
    // -----------------------------------------------------------------------

    /// <summary>
    /// Bayou's Forest and Swamp types give it green and black mana abilities
    /// (CR 305.6). Blood Moon sets the type to Mountain, leaving only red
    /// (CR 305.7).
    /// </summary>
    [Fact]
    public void NonbasicLand_UnderBloodMoon_TapsForRed()
    {
        var bayou = (Permanent)_game.Place(_alice, "Bayou");

        // CR 305.6 — Bayou has one intrinsic ability of each type.
        var baseline = EffectiveManaAbilities.For(bayou, _effects, _alice);
        baseline.Should().HaveCount(2);
        baseline.Should().Contain(a => a.ManaGenerated.Green == 1);
        baseline.Should().Contain(a => a.ManaGenerated.Black == 1);

        var bloodMoon = (Enchantment)_game.Game.CreateCard(_alice, "Blood Moon");
        _zones.MoveCard(bloodMoon, ZoneType.Library, ZoneType.Battlefield, _alice);

        var underBloodMoon = EffectiveManaAbilities.For(bayou, _effects, _alice);

        underBloodMoon.Should().HaveCount(1, "Mountain is Bayou's only basic land type under Blood Moon");
        underBloodMoon[0].ManaGenerated.Red.Should().Be(1);
        underBloodMoon[0].ManaGenerated.Green.Should().Be(0);
        underBloodMoon[0].ManaGenerated.Black.Should().Be(0);
    }

    /// <summary>
    /// Forest's Basic supertype excludes it from Blood Moon. It keeps the
    /// intrinsic {T}: Add {G} granted by its Forest type (CR 305.6).
    /// </summary>
    [Fact]
    public void BasicLand_UnderBloodMoon_Unchanged()
    {
        var forest = new Land(
            "Forest",
            supertypes: new[] { CardSupertype.Basic },
            subtypes: new[] { CardSubtype.Forest });
        forest.SetOwner(_alice);
        forest.SetController(_alice);
        OracleManaBinder.BindBasicLandMana(forest, _alice);
        _zones.MoveCard(forest, ZoneType.Library, ZoneType.Battlefield, _alice);

        var bloodMoon = (Enchantment)_game.Game.CreateCard(_alice, "Blood Moon");
        _zones.MoveCard(bloodMoon, ZoneType.Library, ZoneType.Battlefield, _alice);

        var abilities = EffectiveManaAbilities.For(forest, _effects, _alice);

        abilities.Should().HaveCount(1, "basic supertype is out of Blood Moon's scope");
        abilities[0].ManaGenerated.Green.Should().Be(1);
        abilities[0].ManaGenerated.Red.Should().Be(0);
    }

    /// <summary>
    /// When Blood Moon leaves the battlefield, its layer 4 effect ends.
    /// Bayou's Forest and Swamp types again give it green and black mana
    /// abilities (CR 613.1d, 305.6).
    /// </summary>
    [Fact]
    public void NonbasicLand_AfterBloodMoonLeaves_RegainsIntrinsicAbilities()
    {
        var bayou = (Permanent)_game.Place(_alice, "Bayou");

        var bloodMoon = (Enchantment)_game.Game.CreateCard(_alice, "Blood Moon");
        _zones.MoveCard(bloodMoon, ZoneType.Library, ZoneType.Battlefield, _alice);

        // Sanity: Bayou is currently a Mountain.
        EffectiveManaAbilities.For(bayou, _effects, _alice)
            .Should().ContainSingle().Which.ManaGenerated.Red.Should().Be(1);

        _zones.MoveCard(bloodMoon, ZoneType.Battlefield, ZoneType.Graveyard);

        var restored = EffectiveManaAbilities.For(bayou, _effects, _alice);
        restored.Should().HaveCount(2, "Forest and Swamp each give Bayou one ability");
        restored.Should().Contain(a => a.ManaGenerated.Green == 1);
        restored.Should().Contain(a => a.ManaGenerated.Black == 1);
        restored.Should().NotContain(a => a.ManaGenerated.Red == 1);
    }
}
