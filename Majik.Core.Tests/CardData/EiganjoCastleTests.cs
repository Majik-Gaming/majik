using Majik.Core.CardData;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for Eiganjo Castle.
///
/// Eiganjo Castle (Champions of Kamigawa) — Legendary Land.
/// Oracle text:
///   "{T}: Add {W}.
///    {W}, {T}: Prevent the next 2 damage that would be dealt to target
///     legendary creature this turn."
///
/// CR 615: a finite shield protects the chosen legendary creature for this turn.
/// </summary>
public class EiganjoCastleTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private Creature OnBattlefield(Creature creature, Player owner)
    {
        creature.SetOwner(owner);
        creature.SetController(owner);
        _game.Place(owner, creature);
        return creature;
    }

    private async Task ActivateAndResolve(ActivatedAbility ability, object? chosen)
    {
        var ctx = _game.Context(_alice);

        var agent = new ScriptedAgent();
        if (chosen != null)
        {
            agent.QueueTargets(new[] { chosen });
            await ChooseTargets(ability, agent, ctx);
        }
        else
        {
            // No seat may answer "none" for a required target (#4611): the
            // ability is arranged as holding none.
            ability.SetChosenTargets(ability.TargetRequests
                .Select(_ => (IReadOnlyList<object>)System.Array.Empty<object>()).ToList());
        }
        await ability.ResolveAsync(agent, ctx);
    }

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Eiganjo_IsLegendary()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);

        eiganjo.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    [Fact]
    public void Eiganjo_IsLand()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);

        eiganjo.HasType(CardType.Land).Should().BeTrue();
    }

    [Fact]
    public void Eiganjo_OwnerAndControllerAreSet()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);

        eiganjo.Owner.Should().BeSameAs(_alice);
        eiganjo.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // {T}: Add {W} mana ability
    // -----------------------------------------------------------------------

    [Fact]
    public void Eiganjo_HasExactlyOneManaAbility()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);

        eiganjo.Abilities.OfType<ManaAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void Eiganjo_ManaAbility_ProducesWhite()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);
        var mana = eiganjo.Abilities.OfType<ManaAbility>().Single();

        mana.ManaGenerated.White.Should().Be(1, "Eiganjo Castle taps for exactly one {W}");
        mana.ManaGenerated.Generic.Should().Be(0, "no colorless component");
    }

    // -----------------------------------------------------------------------
    // {W}, {T}: Prevent the next 2 damage to target legendary creature
    // -----------------------------------------------------------------------

    [Fact]
    public void Eiganjo_HasExactlyOneActivatedAbility()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);

        eiganjo.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1,
            "only the prevent ability; the mana ability is a ManaAbility, not ActivatedAbility");
    }

    [Fact]
    public void Eiganjo_PreventAbility_HasManaCostCost()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<ManaCostCost>().Should().HaveCount(1);
    }

    [Fact]
    public void Eiganjo_PreventAbility_ManaCostIsW()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();
        var manaCost = ability.Costs.OfType<ManaCostCost>().Single().Cost;

        manaCost.White.Should().Be(1, "the {W} component");
        manaCost.Generic.Should().Be(0, "no generic component");
    }

    [Fact]
    public void Eiganjo_PreventAbility_HasTapSelfCost()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        // The {T} symbol is built as an AdditionalCost.Tap on the source.
        ability.Costs.OfType<AdditionalCost>()
            .Should().ContainSingle("the {T} symbol composes a tap-self additional cost");
    }

    [Fact]
    public void Eiganjo_PreventAbility_HasExactlyTwoCosts()
    {
        var eiganjo = (Land)NamedCardFactory.Create("Eiganjo Castle", _alice);
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.Should().HaveCount(2, "ManaCostCost({W}) + tap-self");
    }

    // -----------------------------------------------------------------------
    // Prevent-damage effect — real targeted prevention (PLAN 01 Slice F)
    // -----------------------------------------------------------------------

    [Fact]
    public void Eiganjo_PreventAbility_DeclaresATargetRequest()
    {
        var eiganjo = (Land)_game.Place(_alice, "Eiganjo Castle");
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        ability.TargetRequests.Should().HaveCount(1,
            "the prevent effect targets a legendary creature");
        ability.TargetRequests[0].MinTargets.Should().Be(1);
        ability.TargetRequests[0].MaxTargets.Should().Be(1);
    }

    [Fact]
    public async Task Eiganjo_PreventsNext2Damage_ToChosenLegendaryCreature()
    {
        var bus = _game.Services.Replacements;
        var eiganjo = (Land)_game.Place(_alice, "Eiganjo Castle");
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        var legend = OnBattlefield(
            new Creature("Legendary Bear", "{1}{G}", 2, 2, new[] { CardSupertype.Legendary }), _alice);

        await ActivateAndResolve(ability, legend);

        // 3 incoming damage to the chosen creature → 2 prevented, 1 passes.
        var src = new Creature("Attacker", "{2}{R}", 3, 3);
        bus.Apply(new DamageIntent(src, 3, TargetCreature: legend))!
            .Amount.Should().Be(3 - 2, "Eiganjo's 2-point pool is prevented from the chosen creature");
    }

    [Fact]
    public async Task Eiganjo_DoesNotPrevent_DamageToOtherCreatures()
    {
        var bus = _game.Services.Replacements;
        var eiganjo = (Land)_game.Place(_alice, "Eiganjo Castle");
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        var legend = OnBattlefield(
            new Creature("Legendary Bear", "{1}{G}", 2, 2, new[] { CardSupertype.Legendary }), _alice);
        var bystander = OnBattlefield(new Creature("Plain Bear", "{1}{G}", 2, 2), _bob);

        await ActivateAndResolve(ability, legend);

        var src = new Creature("Attacker", "{2}{R}", 3, 3);
        bus.Apply(new DamageIntent(src, 2, TargetCreature: bystander))!
            .Amount.Should().Be(2, "the shield is bound to the chosen creature only");
    }

    [Fact]
    public async Task Eiganjo_NoTargetChosen_FizzlesCleanly_NoShieldRegistered()
    {
        var bus = _game.Services.Replacements;
        var eiganjo = (Land)_game.Place(_alice, "Eiganjo Castle");
        var ability = eiganjo.Abilities.OfType<ActivatedAbility>().Single();

        var legend = OnBattlefield(
            new Creature("Legendary Bear", "{1}{G}", 2, 2, new[] { CardSupertype.Legendary }), _alice);

        // CR 608.2b — no legal target supplied → no shield registered.
        await ActivateAndResolve(ability, chosen: null);

        var src = new Creature("Attacker", "{2}{R}", 3, 3);
        bus.Apply(new DamageIntent(src, 3, TargetCreature: legend))!
            .Amount.Should().Be(3, "no target was chosen, so no damage is prevented");
    }

    /// <summary>CR 601.2c — choose the ability's targets and record them. No
    /// cost is paid: these tests are about the effect.</summary>
    private async Task ChooseTargets(ActivatedAbility ability, ScriptedAgent agent, GameContext ctx) =>
        ability.SetChosenTargets(await Majik.Core.Targeting.TargetCollection.CollectAsync(
            ability.TargetRequests, card: null, ctx, agent, throwOnInsufficient: false, ct: default));
}
