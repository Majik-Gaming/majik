using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardData.SpellTemplates.Templates.Bespoke;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData.SpellTemplates.Templates.Bespoke;

public class DamagePreventionTemplateTests
{
    private readonly TestGame _game = new();
    private SpellBindContext Ctx(string text, ReplacementBus? bus, Player? caster = null)
        => new(new CardEntity { Name = "X", OracleText = text },
            caster ?? _game.Alice, _ => _, Effects: null, Stack: null,
            Replacements: bus);

    // -------- Family B: Prevent all damage to you and permanents/creatures you control --------

    [Theory]
    [InlineData("Prevent all damage that would be dealt to you and permanents you control this turn.")]
    [InlineData("Prevent all damage that would be dealt to you and creatures you control this turn.")]
    public void PreventAllToYouAndPermanents_BindsForFamilyTexts(string oracle)
    {
        new PreventAllDamageToYouAndPermanentsTemplate().TryBind(Ctx(oracle, _game.Services.Replacements))
            .Should().NotBeNull();
    }

    [Fact]
    public void PreventAllToYouAndPermanents_GatesOnReplacementsBus()
    {
        new PreventAllDamageToYouAndPermanentsTemplate().TryBind(Ctx(
            "Prevent all damage that would be dealt to you and permanents you control this turn.",
            bus: null))
            .Should().BeNull();
    }

    [Fact]
    public void PreventAllToYouAndPermanents_DoesNotBindTrailingRider()
    {
        // Channel Harm-style — trailing "by sources you don't control" / rider.
        // The lead clause has extra qualifier so the strict pattern rejects it.
        new PreventAllDamageToYouAndPermanentsTemplate().TryBind(Ctx(
            "Prevent all damage that would be dealt to you and permanents you control this turn by sources you don't control.",
            _game.Services.Replacements))
            .Should().BeNull();
    }

    [Fact]
    public void PreventAllToYouAndPermanents_Rehydrate_BlocksDamageToCasterAndPermanents()
    {
        var bus = _game.Services.Replacements;
        var caster = _game.Alice;
        var opp = _game.Bob;
        var spell = new PreventAllDamageToYouAndPermanentsTemplate().TryBind(Ctx(
            "Prevent all damage that would be dealt to you and permanents you control this turn.",
            bus, caster));
        spell.Should().NotBeNull();

        foreach (var fx in spell!.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null, Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty)))
        {
            fx.Execute();
        }

        var src = new Creature("src", "", 3, 3);
        var myCreature = _game.Place(caster, new Creature("mine", "", 2, 2));
        var oppCreature = _game.Place(opp, new Creature("yours", "", 2, 2));

        // Damage to caster: prevented.
        bus.Apply(new DamageIntent(src, 3, TargetPlayer: caster)).Should().BeNull();
        // Damage to caster's creature: prevented.
        bus.Apply(new DamageIntent(src, 2, TargetCreature: myCreature)).Should().BeNull();
        // Damage to opponent's creature: passes.
        bus.Apply(new DamageIntent(src, 2, TargetCreature: oppCreature)).Should().NotBeNull();
        // Damage to opponent (player): passes.
        bus.Apply(new DamageIntent(src, 3, TargetPlayer: opp)).Should().NotBeNull();
    }

    // -------- Family C: Prevent all combat damage to players --------

    [Theory]
    [InlineData("Prevent all combat damage that would be dealt to players this turn.")]
    public void PreventAllCombatDamageToPlayers_Binds(string oracle)
    {
        new PreventAllCombatDamageToPlayersTemplate().TryBind(Ctx(oracle, _game.Services.Replacements))
            .Should().NotBeNull();
    }

    [Fact]
    public void PreventAllCombatDamageToPlayers_GatesOnReplacementsBus()
    {
        new PreventAllCombatDamageToPlayersTemplate().TryBind(Ctx(
            "Prevent all combat damage that would be dealt to players this turn.",
            bus: null))
            .Should().BeNull();
    }

    [Fact]
    public void PreventAllCombatDamageToPlayers_DoesNotBindFog()
    {
        // Plain Fog — no "to players" filter, belongs to FogTemplate.
        new PreventAllCombatDamageToPlayersTemplate().TryBind(Ctx(
            "Prevent all combat damage that would be dealt this turn.",
            _game.Services.Replacements))
            .Should().BeNull();
    }

    [Fact]
    public void PreventAllCombatDamageToPlayers_Rehydrate_PreventsOnlyPlayerBoundCombatDamage()
    {
        var bus = _game.Services.Replacements;
        var spell = new PreventAllCombatDamageToPlayersTemplate().TryBind(Ctx(
            "Prevent all combat damage that would be dealt to players this turn.",
            bus));
        spell.Should().NotBeNull();

        foreach (var fx in spell!.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null, Targets: Array.Empty<IReadOnlyList<object>>(),
            Mana: PaymentPlan.Empty)))
        {
            fx.Execute();
        }

        var attacker = new Creature("a", "", 4, 4);
        var blocker = new Creature("b", "", 2, 2);
        var defender = _game.Bob;

        bus.Apply(new DamageIntent(attacker, 4, TargetPlayer: defender) { IsCombatDamage = true }).Should().BeNull();
        bus.Apply(new DamageIntent(attacker, 4, TargetCreature: blocker) { IsCombatDamage = true })
            .Should().NotBeNull("creature-bound combat damage still resolves");
    }

    // -------- End-to-end: real cards bind via OracleSpellBinder.Registry --------

    [Theory]
    [InlineData("Endure", "Prevent all damage that would be dealt to you and permanents you control this turn.")]
    [InlineData("Safe Passage", "Prevent all damage that would be dealt to you and creatures you control this turn.")]
    [InlineData("Commencement of Festivities", "Prevent all combat damage that would be dealt to players this turn.")]
    [InlineData("Defend the Hearth", "Prevent all combat damage that would be dealt to players this turn.")]
    public void OracleBinder_BindsRealCards(string cardName, string oracleText)
    {
        var bus = _game.Services.Replacements;
        var entity = new CardEntity { Name = cardName, OracleText = oracleText };
        var caster = _game.Alice;

        var spell = Majik.Core.CardData.OracleSpellBinder.Bind(
            entity, caster, _ => _, effects: null, stack: null, replacements: bus);

        spell.Should().NotBeNull($"{cardName} should bind via the registry");
    }

    [Theory]
    [InlineData("Hold at Bay", 7)]
    [InlineData("Mending Hands", 4)]
    [InlineData("Shieldmate's Blessing", 3)]
    public void GeneratedDefinition_BindsFinitePreventionToItsTarget(string cardName, int amount)
    {
        var card = _game.Place(_game.Alice, cardName, Majik.Core.Zones.ZoneType.Hand);
        var spell = card.Definition?.Faces.Single().Spell;
        var shield = Assert.IsType<EffectDef.PreventDamage>(spell?.Effect);

        Assert.Equal(new Affected.Target(0), shield.Recipient);
        Assert.Equal(QuantityDef.Of(amount), shield.Amount);
    }
}
