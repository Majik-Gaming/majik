using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Spirit Mantle (New Phyrexia, {1}{W}).
///
/// Enchantment — Aura. Oracle text (verified against Scryfall 2026-06-02):
///   "Enchant creature
///    Enchanted creature gets +1/+1 and has protection from creatures."
///
/// A Bogles-style protection aura: a fixed +1/+1 pump plus protection from
/// creatures (CR 702.16), which — among other things — makes the enchanted
/// creature unblockable by creatures (CR 509.1b / 702.16e). Combines the
/// fixed +X/+X aura posture of <see cref="EtherealArmorFactory"/> /
/// <see cref="CartoucheOfSolidarityFactory"/> with the dynamic
/// protection-grant wiring of <see cref="SwordOfFireAndIceFactory"/>
/// (a Layer-6 <see cref="Majik.Core.Effects.AbilityEffects"/> grant re-projecting a
/// <see cref="ProtectionAbility"/> onto the live enchanted creature).
///
/// ## Implementation
///
/// - Card identity (Enchantment — Aura, {1}{W}, white color indicator) is
///   materialised from the embedded JSON definition (<c>spirit-mantle.json</c>)
///   via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
///   <see cref="CardDefinitionFactory.Build"/>, matching the JSON-driven aura
///   posture of <see cref="EtherealArmorFactory"/>.
/// - <b>Static "+1/+1"</b> — <see cref="Majik.Core.Effects.PtEffects.AttachedBoost"/> at
///   Layer 7c (CR 613).
/// - <b>"Protection from creatures"</b> — CR 702.16: a Layer 6
///   <see cref="Majik.Core.Effects.AbilityEffects"/> grant of
///   <see cref="ProtectionAbility"/>("creatures") to the enchanted creature.
///   The Aura itself has no protection.
/// - <b>"Enchant creature"</b> — the standard bare card-type clause. The
///   cast-time predicate is the generic "creature" filter (CR 702.5b /
///   303.4c), built through the shared <see cref="AuraSpellDefinitionBuilder"/>.
/// </summary>
[CardName("Spirit Mantle")]
public static class SpiritMantleFactory
{
    public const string CardName = "Spirit Mantle";
    public const string Slug = "spirit-mantle";
    public const string PrintedManaCost = "{1}{W}";

    public const int PowerBoost = 1;
    public const int ToughnessBoost = 1;

    /// <summary>CR 702.16 quality bucket for protection from creatures —
    /// the plural <see cref="Majik.Core.Rules.Protection.HasProtectionFromCardType"/>
    /// matches for <see cref="CardType.Creature"/>.</summary>
    public const string ProtectionQuality = "creatures";

    /// <summary>Printed oracle text — kept for documentation parity.</summary>
    public const string OracleText =
        "Enchant creature\n" +
        "Enchanted creature gets +1/+1 and has protection from creatures.";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// The card as a game builds it: "+1/+1" (CR 613 Layer 7c) and "has
    /// protection from creatures" (CR 702.16, 613.1f) are registered while the
    /// Mantle is on the battlefield (CR 611.3a), for what it is attached to.
    /// </summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            PtEffects.AttachedBoost(source, PowerBoost, ToughnessBoost));
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            AbilityEffects.AttachedHas(source, GrantedAbility.Protection(ProtectionQuality)));
        return card;
    }

    /// <summary>The printed card.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Enchantment)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Spirit Mantle —
    /// "Enchant creature" → a single creature target (CR 702.5b / 303.4c). On
    /// resolution the Mantle enters the battlefield already attached to the
    /// chosen creature (CR 303.4f).
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target creature",
            battlefield: battlefield,
            predicate: p => CurrentCharacteristics.HasType(p, CardType.Creature));
    }
}
