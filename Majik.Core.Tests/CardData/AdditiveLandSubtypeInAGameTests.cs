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

/// <summary>CR 305.6–7: the live land grant preserves existing types and mana, including on the source.</summary>
public class AdditiveLandSubtypeInAGameTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private ContinuousEffectsService _effects => _game.Services.Effects;
    private ZoneService _zones => _game.Services.Zones;

    private Land BuildLand(string name) => (Land)_game.Game.CreateCard(_alice, name);

    // -----------------------------------------------------------------------
    // Urborg — "Each land is a Swamp in addition to its other land types."
    // -----------------------------------------------------------------------

    [Fact]
    public void Urborg_GrantsSwampAndBlackManaToEveryLand()
    {
        // A basic Mountain already on the battlefield.
        var mountain = new Land("Mountain",
            new[] { CardSupertype.Basic }, new[] { CardSubtype.Mountain });
        OracleManaBinderBasic(mountain);
        _zones.MoveCard(mountain, ZoneType.Library, ZoneType.Battlefield, _alice);

        var urborg = BuildLand("Urborg, Tomb of Yawgmoth");
        _zones.MoveCard(urborg, ZoneType.Library, ZoneType.Battlefield, _alice);

        var subtypes = _effects.Compute(mountain).Subtypes;
        subtypes.Should().Contain(CardSubtype.Mountain, "printed subtype preserved (additive)");
        subtypes.Should().Contain(CardSubtype.Swamp, "Urborg grants Swamp to every land");

        var abilities = EffectiveManaAbilities.For(mountain, _effects, _alice);
        abilities.Should().Contain(a => a.ManaGenerated.Red == 1, "printed {R} preserved");
        abilities.Should().Contain(a => a.ManaGenerated.Black == 1, "granted Swamp taps for {B} (CR 305.6)");
    }

    [Fact]
    public void Urborg_SelfTapsForBlack()
    {
        var urborg = BuildLand("Urborg, Tomb of Yawgmoth");
        _zones.MoveCard(urborg, ZoneType.Library, ZoneType.Battlefield, _alice);

        var abilities = EffectiveManaAbilities.For(urborg, _effects, _alice);
        abilities.Should().ContainSingle("Urborg self-applies Swamp → one synthesized {B} ability");
        abilities[0].ManaGenerated.Black.Should().Be(1);
    }

    [Fact]
    public void Urborg_RemovedFromBattlefield_RevertsGrant()
    {
        var mountain = new Land("Mountain",
            new[] { CardSupertype.Basic }, new[] { CardSubtype.Mountain });
        _zones.MoveCard(mountain, ZoneType.Library, ZoneType.Battlefield, _alice);

        var urborg = BuildLand("Urborg, Tomb of Yawgmoth");
        _zones.MoveCard(urborg, ZoneType.Library, ZoneType.Battlefield, _alice);

        _effects.Compute(mountain).Subtypes.Should().Contain(CardSubtype.Swamp);

        // Urborg leaves → grant reverts (lifecycle unregisters on CardMovedEvent).
        _zones.MoveCard(urborg, ZoneType.Battlefield, ZoneType.Graveyard, _alice);

        _effects.Compute(mountain).Subtypes.Should().NotContain(CardSubtype.Swamp,
            "removing Urborg reverts the additive grant");
        _effects.Compute(mountain).Subtypes.Should().Contain(CardSubtype.Mountain,
            "the land keeps its own printed subtype");
    }

    [Fact]
    public void Urborg_LandAlreadySwamp_IsUnaffected_NoDuplicateManaAbility()
    {
        // A basic Swamp already on the battlefield — additive grant re-adds an
        // already-present subtype, so nothing changes and no {B} is doubled.
        var swamp = new Land("Swamp",
            new[] { CardSupertype.Basic }, new[] { CardSubtype.Swamp });
        OracleManaBinderBasic(swamp);
        _zones.MoveCard(swamp, ZoneType.Library, ZoneType.Battlefield, _alice);

        var urborg = BuildLand("Urborg, Tomb of Yawgmoth");
        _zones.MoveCard(urborg, ZoneType.Library, ZoneType.Battlefield, _alice);

        _effects.Compute(swamp).Subtypes.Should().Contain(CardSubtype.Swamp);
        EffectiveManaAbilities.For(swamp, _effects, _alice)
            .Should().ContainSingle("a printed Swamp taps for {B} once — additive grant adds no duplicate")
            .Which.ManaGenerated.Black.Should().Be(1);
    }

    // -----------------------------------------------------------------------
    // Yavimaya — "Each land is a Forest in addition to its other land types."
    // -----------------------------------------------------------------------

    [Fact]
    public void Yavimaya_GrantsForestAndGreenManaToEveryLand()
    {
        var mountain = new Land("Mountain",
            new[] { CardSupertype.Basic }, new[] { CardSubtype.Mountain });
        OracleManaBinderBasic(mountain);
        _zones.MoveCard(mountain, ZoneType.Library, ZoneType.Battlefield, _alice);

        var yavimaya = BuildLand("Yavimaya, Cradle of Growth");
        _zones.MoveCard(yavimaya, ZoneType.Library, ZoneType.Battlefield, _alice);

        var subtypes = _effects.Compute(mountain).Subtypes;
        subtypes.Should().Contain(CardSubtype.Mountain, "printed subtype preserved (additive)");
        subtypes.Should().Contain(CardSubtype.Forest, "Yavimaya grants Forest to every land");

        var abilities = EffectiveManaAbilities.For(mountain, _effects, _alice);
        abilities.Should().Contain(a => a.ManaGenerated.Green == 1, "granted Forest taps for {G} (CR 305.6)");
    }

    [Fact]
    public void Yavimaya_SelfTapsForGreen()
    {
        var yavimaya = BuildLand("Yavimaya, Cradle of Growth");
        _zones.MoveCard(yavimaya, ZoneType.Library, ZoneType.Battlefield, _alice);

        var abilities = EffectiveManaAbilities.For(yavimaya, _effects, _alice);
        abilities.Should().ContainSingle("Yavimaya self-applies Forest → one synthesized {G} ability");
        abilities[0].ManaGenerated.Green.Should().Be(1);
    }

    // -----------------------------------------------------------------------
    // Negatives
    // -----------------------------------------------------------------------

    [Fact]
    public void APrintedForestDoesNotGiveItsSubtypeToOtherLands()
    {
        var mountain = (Land)_game.Place(_alice, "Mountain");
        _game.Enter(_alice, "Forest");

        _effects.Compute(mountain).Subtypes.Should().Equal(CardSubtype.Mountain);
        EffectiveManaAbilities.For(mountain, _effects, _alice).Should().ContainSingle()
            .Which.ManaGenerated.Red.Should().Be(1);
    }

    /// <summary>Give a basic land its printed tap-for-color mana ability so
    /// the additive-vs-replacement detection has a printed ability to merge
    /// with (mirrors what OracleManaBinder does in prod for the basic).</summary>
    private void OracleManaBinderBasic(Land land)
    {
        land.SetOwner(_alice);
        land.SetController(_alice);
        OracleManaBinder.BindBasicLandMana(land, _alice);
    }
}
