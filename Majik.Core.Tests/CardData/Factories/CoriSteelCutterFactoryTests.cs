using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Cori-Steel Cutter — Cori-Steel Cutter
/// (Tarkir: Dragonstorm, Artifact — Equipment {1}{R}).
///
/// Oracle text (Scryfall, 2025-04-11):
///   "Equipped creature gets +1/+1 and has trample and haste.
///    Flurry — Whenever you cast your second spell each turn, create a 1/1
///    white Monk creature token with prowess. You may attach this Equipment
///    to it.
///    Equip {1}{R}"
///
/// Covers:
/// - Card identity (name, Artifact + Equipment subtype, mana cost, owner /
///   controller).
/// - Ability set: a single Flurry <see cref="TriggeredAbility"/> + a single
///   Equip <see cref="ActivatedAbility"/>.
/// - Static +1/+1 + granted trample + haste apply at Layers 6 / 7c while
///   attached.
/// - Flurry trigger fires on the controller's second cast each turn,
///   spawns a 1/1 Monk token with the Prowess keyword marker, and
///   attaches Cori-Steel Cutter to that token.
/// - Equip {1}{R} attaches to the first controller-side creature.
/// - <see cref="NamedCardFactory"/> dispatch entry.
/// </summary>
[Trait("Color", "R")]
public class CoriSteelCutterFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    private static readonly string[] Library = Enumerable.Repeat("Wastes", 6).ToArray();

    private static TestGame NewGame() => new(alice: new(Deck: Library), bob: new(Deck: Library));

    private static async Task CastFog(TestGame game, Player caster)
    {
        var fog = game.Place(caster, "Fog", ZoneType.Hand);
        game.AddMana(caster, "G");
        (await game.CastAsync(caster, fog)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void CoriSteelCutter_Identity_ArtifactEquipment_AtCost1R()
    {
        var c = (Artifact)NamedCardFactory.Create("Cori-Steel Cutter", _alice);

        c.Name.Should().Be("Cori-Steel Cutter");
        c.ManaCost.Should().Be("{1}{R}");
        c.Should().BeOfType<Artifact>();
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Equipment).Should().BeTrue(
            "Cori-Steel Cutter is an Equipment (CR 301.5)");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // Ability set
    // -----------------------------------------------------------------------

    [Fact]
    public void CoriSteelCutter_HasOneTriggeredAbility_Flurry()
    {
        var c = (Artifact)NamedCardFactory.Create("Cori-Steel Cutter", _alice);

        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "Flurry (second-spell-each-turn) is the only triggered ability");
    }

    [Fact]
    public void CoriSteelCutter_HasOneActivatedAbility_Equip()
    {
        var c = (Artifact)NamedCardFactory.Create("Cori-Steel Cutter", _alice);

        c.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1,
            "Equip {1}{R} is the only activated ability");
    }

    // -----------------------------------------------------------------------
    // Static +1/+1 + trample + haste while attached
    // -----------------------------------------------------------------------

    /// <summary>
    /// "Equipped creature gets +1/+1 and has trample and haste."
    /// CR 613 — Layer 7c for the +1/+1 boost, Layer 6 for the granted
    /// keywords. Both gate on the source being on the battlefield AND attached.
    /// </summary>
    [Fact]
    public void CoriSteelCutter_WhileAttached_PumpsEquippedCreaturePlusOnePlusOne_AndGrantsTrampleHaste()
    {
        using var game = NewGame();
        var cutter = (Permanent)game.Place(game.Alice, "Cori-Steel Cutter");
        var bearer = (Creature)game.Place(game.Alice, "Grizzly Bears");

        cutter.AttachTo(bearer);

        bearer.Power.Should().Be(3, "+1 to base 2 power while equipped");
        bearer.Toughness.Should().Be(3, "+1 to base 2 toughness while equipped");
        var keywords = game.Services.Effects.Compute(bearer).Keywords;
        keywords.Should().Contain("Trample", "Cori-Steel Cutter grants trample to the equipped creature (Layer 6)");
        keywords.Should().Contain("Haste", "Cori-Steel Cutter grants haste to the equipped creature (Layer 6)");
    }

    [Fact]
    public void CoriSteelCutter_WhileNotAttached_DoesNotBuffOtherCreatures()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Cori-Steel Cutter");
        var loner = (Creature)game.Place(game.Alice, "Grizzly Bears");

        loner.Power.Should().Be(2);
        loner.Toughness.Should().Be(2);
    }

    // -----------------------------------------------------------------------
    // Flurry trigger — second spell each turn
    // -----------------------------------------------------------------------

    /// <summary>
    /// Flurry — "Whenever you cast your second spell each turn, create a 1/1
    /// white Monk creature token with prowess. You may attach this Equipment
    /// to it." CR 603.1.
    /// </summary>
    [Fact]
    public async Task Flurry_SecondSpellThisTurn_SpawnsMonkTokenAndAttachesCutter()
    {
        using var game = NewGame();
        var cutter = (Permanent)game.Place(game.Alice, "Cori-Steel Cutter");
        game.Script(game.Alice).QueueYesNo(true);

        await CastFog(game, game.Alice);
        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().BeEmpty(
            "Flurry requires the controller's SECOND cast — first cast is silent");
        await CastFog(game, game.Alice);

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should()
            .ContainSingle("Flurry spawns exactly one Monk token").Subject;
        token.Name.Should().Be("Monk Token");
        token.IsToken.Should().BeTrue("CR 111 — Flurry creates a token");
        token.HasSubtype(CardSubtype.Monk).Should().BeTrue("the spawned token carries the Monk creature subtype");
        token.BasePower.Should().Be(1);
        token.BaseToughness.Should().Be(1);
        token.Controller.Should().BeSameAs(game.Alice);
        token.Abilities.OfType<KeywordAbility>().Should().Contain(a => a.Keyword == "Prowess");
        token.Abilities.OfType<TriggeredAbility>().Should().ContainSingle(a => a.KeywordName == "Prowess",
            "CR 702.108 — the token's prowess is a triggered ability");
        cutter.AttachedTo.Should().BeSameAs(token);
    }

    /// <summary>The count is per turn (CR 500.1): the first cast of a new turn is
    /// the first again.</summary>
    [Fact]
    public async Task Flurry_PerTurnCount_ResetsOnTurnStart()
    {
        using var game = NewGame();
        game.Place(game.Alice, "Cori-Steel Cutter");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        int Monks() => game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Monk Token");

        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);
        Monks().Should().Be(1);

        await game.RunTurnAsync(game.Alice);
        game.SetTurn(game.Alice, turn: 2);
        await CastFog(game, game.Alice);
        Monks().Should().Be(1, "the first cast of the new turn is once again the first cast");
        await CastFog(game, game.Alice);
        Monks().Should().Be(2, "the second cast of the new turn fires Flurry");
    }

    // -----------------------------------------------------------------------
    // Equip {1}{R}
    // -----------------------------------------------------------------------

    /// <summary>
    /// Equip {1}{R} — "Attach to target creature you control." (CR 702.6).
    /// v1 picker is deterministic: the first controller-side creature on
    /// the battlefield.
    /// </summary>
    [Fact]
    public void EquipActivation_AttachesToFirstControllerSideCreature()
    {
        var cutter = (Artifact)NamedCardFactory.Create("Cori-Steel Cutter", _alice);
        cutter.SetZone(ZoneType.Battlefield);
        _alice.Zones.Battlefield.AddCard(cutter);

        var bearer = new Creature("Bear", "1G", 2, 2) { Owner = _alice, Controller = _alice };
        bearer.SetZone(ZoneType.Battlefield);
        _alice.Zones.Battlefield.AddCard(bearer);

        var equip = cutter.Abilities.OfType<ActivatedAbility>().Single();
        foreach (var effect in equip.Effects)
        {
            effect.Execute();
        }

        cutter.AttachedTo.Should().BeSameAs(bearer,
            "Equip attaches Cori-Steel Cutter to the first controller-side creature");
    }

    // -----------------------------------------------------------------------
    // NamedCardFactory dispatch
    // -----------------------------------------------------------------------
}
