using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for the generated <see cref="Majik.Core.CardData.Defined.Generated.SunbeamSpellbomb"/> — Artifact {1} with two
/// sacrifice-self activated abilities (mirrors Aether Spellbomb's shape, but
/// neither mode targets):
///   "{W}, Sacrifice this artifact: You gain 5 life."
///   "{1}, Sacrifice this artifact: Draw a card."
///
/// Covers:
/// - Card identity (Artifact, {1}, owner / controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Ability shape: two <see cref="ActivatedAbility"/>s with the correct costs
///   and no targets.
/// - Lifegain-mode resolution: controller gains 5 life, spellbomb sacrificed.
/// - Cantrip-mode resolution: controller draws 1, spellbomb sacrificed.
/// </summary>
public class SunbeamSpellbombTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void SunbeamSpellbomb_IsArtifact_WithOneManaCost()
    {
        var bomb = (Artifact)NamedCardFactory.Create("Sunbeam Spellbomb", _alice);

        bomb.HasType(CardType.Artifact).Should().BeTrue();
        bomb.Name.Should().Be("Sunbeam Spellbomb");
        bomb.ManaCost.Should().Be("{1}");
        bomb.Owner.Should().BeSameAs(_alice);
        bomb.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_SunbeamSpellbomb()
    {
        var card = NamedCardFactory.Create("Sunbeam Spellbomb", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Sunbeam Spellbomb");
        card.HasType(CardType.Artifact).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void SunbeamSpellbomb_HasTwoActivatedAbilities()
    {
        var bomb = (Artifact)NamedCardFactory.Create("Sunbeam Spellbomb", _alice);

        bomb.Abilities.OfType<ActivatedAbility>().Should().HaveCount(2);
    }

    [Fact]
    public void LifegainAbility_HasW_AndSacrifice_AndNoTargets()
    {
        var bomb = (Artifact)NamedCardFactory.Create("Sunbeam Spellbomb", _alice);

        // The two abilities are distinguished by their mana cost; both have
        // zero targets.
        var lifegain = bomb.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<ManaCostCost>().Any(c => c.Description.Contains("W")));

        lifegain.Costs.OfType<ManaCostCost>()
            .Should().ContainSingle(c => c.Description.Contains("W"),
                "the lifegain mode costs {W}");
        lifegain.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Sacrifice,
                "the lifegain mode sacrifices the spellbomb");
        lifegain.TargetRequests.Should().BeEmpty();
    }

    [Fact]
    public void DrawAbility_Has1Generic_AndSacrifice_AndNoTargets()
    {
        var bomb = (Artifact)NamedCardFactory.Create("Sunbeam Spellbomb", _alice);

        var draw = bomb.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<ManaCostCost>().Any(c => c.Description.Contains("1")));

        draw.Costs.OfType<ManaCostCost>()
            .Should().ContainSingle(c => c.Description.Contains("1"),
                "the cantrip mode costs {1}");
        draw.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle(c => c.CostType == AdditionalCostType.Sacrifice,
                "the cantrip mode sacrifices the spellbomb");
        draw.TargetRequests.Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // {W}, sac: you gain 5 life
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Activate_Lifegain_GainsFiveLife_AndSacrificesSpellbomb()
    {
        using var game = new TestGame();
        var bomb = await ActivateAsync(game, "W");

        game.Alice.LifeTotal.Should().Be(25, "CR 119.3");
        bomb.Zone.Should().Be(ZoneType.Graveyard);
    }

    // -----------------------------------------------------------------------
    // {1}, sac: draw a card
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Activate_Cantrip_DrawsACard_AndSacrificesSpellbomb()
    {
        using var game = new TestGame();
        var top = game.Place(game.Alice, "Island", ZoneType.Library);
        var bomb = await ActivateAsync(game, "1");

        game.Alice.Zones.Hand.GetCards().Should().Contain(top);
        bomb.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Activate_Cantrip_EmptyLibrary_NoDraw_ButStillSacrifices()
    {
        using var game = new TestGame();
        var bomb = await ActivateAsync(game, "1");

        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        bomb.Zone.Should().Be(ZoneType.Graveyard);
    }

    // The two abilities are told apart by their mana: {W} or {1}.
    private static async Task<Artifact> ActivateAsync(TestGame game, string mana)
    {
        var bomb = (Artifact)game.Place(game.Alice, "Sunbeam Spellbomb");
        game.AddMana(game.Alice, mana);
        var ability = bomb.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<ManaCostCost>().Any(c => c.Description.Contains(mana)));
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        return bomb;
    }
}
