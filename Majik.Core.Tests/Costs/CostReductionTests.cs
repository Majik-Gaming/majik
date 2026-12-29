using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Artifact = Majik.Core.Cards.Artifact;
using Creature = Majik.Core.Cards.Creature;
using Majik.TestSupport;

public class CostReductionTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void AffinityForArtifacts_ReducesGenericByEachArtifact()
    {
        // 0/4 Kappa Cannoneer-style cost 6, "This spell costs {1} less to
        // cast for each artifact you control." With 3 artifacts on
        // battlefield, effective cost = {3}.
        var card = new Creature("Kappa", "6", 0, 4) { Owner = _alice };
        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card,
            Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Affinity for artifacts"));

        for (var i = 0; i < 3; i++)
        {
            var art = new Artifact($"Art{i}", "") { Owner = _alice, Controller = _alice };
            _game.Place(_alice, art);
        }

        CostReduction.GetEffectiveCost(card, _alice).Generic.Should().Be(3);
    }

    [Fact]
    public void AffinityForArtifacts_NoArtifacts_FullCost()
    {
        var card = new Creature("Kappa", "6", 0, 4) { Owner = _alice };
        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card,
            Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Affinity for artifacts"));
        CostReduction.GetEffectiveCost(card, _alice).Generic.Should().Be(6);
    }

    [Fact]
    public void AffinityForArtifacts_FloorsAtZero()
    {
        var card = new Creature("Cheap", "2U", 1, 1) { Owner = _alice };
        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card,
            Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Affinity for artifacts"));
        for (var i = 0; i < 10; i++)
        {
            _game.Place(_alice, new Artifact($"A{i}", "") { Owner = _alice, Controller = _alice });
        }
        var cost = CostReduction.GetEffectiveCost(card, _alice);
        cost.Generic.Should().Be(0);
        cost.Blue.Should().Be(1); // colored pips untouched
    }

    [Fact]
    public void AffinityBinder_MatchesOracleText()
    {
        var card = new Creature("Test", "6", 0, 4);
        var ok = AffinityBinder.Bind(card,
            new CardEntity { Name = "Test",
              OracleText = "This spell costs {1} less to cast for each artifact you control." });
        ok.Should().BeTrue();
        card.Abilities.OfType<CostModifierAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void AffinityBinder_NonMatching_NoBinding()
    {
        var card = new Creature("Test", "3", 1, 1);
        var ok = AffinityBinder.Bind(card,
            new CardEntity { Name = "Test", OracleText = "Flying. Vigilance." });
        ok.Should().BeFalse();
        card.Abilities.OfType<CostModifierAbility>().Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // Opponent-board-aware cost reduction (ContextReducer / ReducerContext).
    // The caster-only TotalReducer seam could only see the caster's own board;
    // ContextReducer widens the closure's input to the full roster so a
    // reducer can count permanents an OPPONENT controls (Hagra Mauling).
    // -----------------------------------------------------------------------

    private Land Basic(Player owner, CardSubtype subtype, string name)
    {
        var land = new Land(name,
            supertypes: new[] { CardSupertype.Basic },
            subtypes: new[] { subtype })
        {
            Owner = owner,
            Controller = owner,
        };
        _game.Place(owner, land);
        return land;
    }

    [Fact]
    public void OpponentBoardReducer_CountsOpponentPermanents_NotCasterOwn()
    {
        var bob = _game.Bob;

        // "Costs {1} less for each basic land an OPPONENT controls."
        // {4} printed. Caster's own basics must NOT count; only opponent's.
        var card = new Creature("Probe", "4", 0, 1) { Owner = _alice };
        var amount = new CostZoneAmount(CostZoneScope.Opponents, CostZoneMeasure.Count,
            new CostSpellFilter.Both(new CostSpellFilter.Type(CardType.Land),
                new CostSpellFilter.Supertype(CardSupertype.Basic)));
        new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller,
            CostCondition.Always, CostOperation.Reduce, 1, Amount: amount).Materialize(new(card, 0));

        // Caster controls 3 basics (must be ignored), opponent controls 2.
        Basic(_alice, CardSubtype.Plains, "P1");
        Basic(_alice, CardSubtype.Island, "I1");
        Basic(_alice, CardSubtype.Swamp, "S1");
        Basic(bob, CardSubtype.Mountain, "M1");
        Basic(bob, CardSubtype.Forest, "F1");

        var roster = new[] { _alice, bob };
        CostReduction.GetEffectiveCost(card, _alice, roster).Generic.Should().Be(2);
    }

    [Fact]
    public void OpponentBoardReducer_DirectQuoteReadsTheAttachedRoster()
    {
        var card = HagraMaulingFactory.Create(_alice);
        CostReduction.GetEffectiveCost(card, _alice).Generic.Should().Be(1);
        Basic(_game.Bob, CardSubtype.Mountain, "M1");
        CostReduction.GetEffectiveCost(card, _alice).Generic.Should().Be(2);
    }

    [Fact]
    public void HagraMauling_CostsOneLess_WhenOpponentControlsNoBasicLands()
    {
        var bob = _game.Bob;
        var hagra = HagraMaulingFactory.Create(_alice);

        // Opponent controls no basic lands → {2}{B}{B} → {1}{B}{B} (generic 2→1).
        var roster = new[] { _alice, bob };
        var cost = CostReduction.GetEffectiveCost(hagra, _alice, roster);
        cost.Generic.Should().Be(1);
        cost.Black.Should().Be(2);
    }

    [Fact]
    public void HagraMauling_FullCost_WhenOpponentControlsABasicLand()
    {
        var bob = _game.Bob;
        var hagra = HagraMaulingFactory.Create(_alice);
        Basic(bob, CardSubtype.Swamp, "Swamp1");

        var roster = new[] { _alice, bob };
        var cost = CostReduction.GetEffectiveCost(hagra, _alice, roster);
        cost.Generic.Should().Be(2);
        cost.Black.Should().Be(2);
    }

    /// <summary>CR 601.2f. A negated threshold reduces the cost until the count reaches it.</summary>
    [Theory]
    [InlineData(false, 0, 4)]
    [InlineData(false, 1, 2)]
    [InlineData(true, 0, 2)]
    [InlineData(true, 1, 4)]
    public void ARequirementOnTheTurnsSpells_CanBeNegated(bool negated, int spellsCast, int expected)
    {
        var card = new Creature("Probe", "4", 1, 1) { Owner = _alice };
        new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, 2)
        {
            Requirement = new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), 1) { Negated = negated },
        }.Materialize(new(card, 0));
        for (var i = 0; i < spellsCast; i++) _game.Services.TurnState.RecordSpellCast(_alice, new HashSet<ManaColor>());

        CostReduction.GetEffectiveCost(card, _alice).Generic.Should().Be(expected);
    }
}
