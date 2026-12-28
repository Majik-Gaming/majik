using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Sheltered by Ghosts (Duskmourn: House of Horror,
/// {1}{W}).
///
/// Enchantment — Aura. Oracle text (verified against Scryfall 2026-06-02):
///   "Enchant creature you control
///    When this Aura enters, exile target nonland permanent an opponent
///     controls until this Aura leaves the battlefield.
///    Enchanted creature gets +1/+0 and has lifelink and ward {2}."
///
/// A white aura that doubles as removal: it buffs your own creature and
/// simultaneously O-Rings an opposing problem permanent for as long as it
/// sticks around. Structurally it fuses three established shapes:
///
/// - the attached creature boost and ward (CR 613, 702.21a).
/// The enters ability exiles its target until this permanent leaves. The card returns
/// immediately under its owner's control (CR 610.3, 610.3c).
/// - <b>Static "+1/+0 and has lifelink"</b> — a single
///   <see cref="Majik.Core.Effects.PtEffects.AttachedBoost"/> carrying the Layer 7c +1/+0 pump and
///   the Layer 6 Lifelink grant (CR 613). Reads
///   <see cref="Permanent.AttachedTo"/> dynamically and gates on the aura
///   being on the battlefield AND attached (its <c>IsActive</c> check).
/// - <b>"and ward {2}"</b> (CR 702.21a) — a Layer-6
///   <see cref="Majik.Core.Effects.AbilityEffects"/> grant of
///   <see cref="Majik.Core.Effects.GrantedAbility.Ward"/> to the enchanted
///   creature: the keyword and the triggered ability it stands for, the
///   bearer's own (CR 113.8).
/// - <b>Enchant creature you control</b> — the cast-time predicate filters the
///   battlefield to creatures the aura's controller controls (CR 702.5b /
///   303.4c), built through the shared
///   <see cref="AuraSpellDefinitionBuilder"/>.
///
/// ## Lifetime
///
/// The static grants are registered through the card build context while the
/// Aura is on the battlefield (CR 611.3a, 400.7). The enters ability is on the
/// card.
/// </summary>
[CardName("Sheltered by Ghosts")]
public static class ShelteredByGhostsFactory
{
    public const string CardName = "Sheltered by Ghosts";
    public const string Cost = "{1}{W}";
    public const int PowerBoost = 1;
    public const int ToughnessBoost = 0;

    /// <summary>CR 702.21 — printed ward cost: {2}.</summary>
    public const int WardAmount = 2;

    /// <summary>Printed oracle text — kept for documentation parity.</summary>
    public const string OracleText =
        "Enchant creature you control\n" +
        "When this Aura enters, exile target nonland permanent an opponent " +
        "controls until this Aura leaves the battlefield.\n" +
        "Enchanted creature gets +1/+0 and has lifelink and ward {2}.";

    /// <summary>Granted keyword carried on the boost effect: Lifelink
    /// (CR 702.15). Ward {2} is granted separately, as an ability.</summary>
    public static readonly IReadOnlyList<string> GrantedKeywords =
        new[] { "Lifelink" };

    private static readonly TriggeredAbilityDef Entry = new(new TriggerDef.EntersSelf("this Aura"),
            new EffectDef.Exile(new Affected.Target(0)) { UntilSourceLeaves = "this Aura" },
            Seq.Of(TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(
                !ObjectFilter.Is(CardType.Land) & ObjectFilter.Any & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None))));

    /// <summary>
    /// The card as a game builds it: "Enchanted creature gets +1/+0 and has
    /// lifelink and ward {2}" is registered while it is on the battlefield
    /// (CR 611.3a), for what it is attached to.
    /// </summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        // CR 613.4c, 613.1f — the +1/+0 pump and the lifelink grant.
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            PtEffects.AttachedBoost(source, PowerBoost, ToughnessBoost, GrantedKeywords));
        // CR 702.21a — ward is a triggered ability the creature has.
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            AbilityEffects.AttachedHas(source, GrantedAbility.Ward(WardAmount)));
        return card;
    }

    /// <summary>The printed card with its own "enters" ability.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, Cost, subtypes: [CardSubtype.Aura]);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(Entry.Build(card, owner));
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Sheltered by
    /// Ghosts. The printed "Enchant creature you control" clause restricts the
    /// legal target set to creatures the aura's controller controls
    /// (CR 702.5b / 303.4c). On resolution the aura enters the battlefield
    /// already attached to the chosen creature (CR 303.4f).
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        // CR 109.4 / 702 — "you control" is relative to the aura's controller
        // (its owner before it has a distinct controller).
        var controller = aura.Controller ?? aura.Owner;

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target creature you control",
            battlefield: battlefield,
            predicate: p => CurrentCharacteristics.HasType(p, CardType.Creature)
                            && ReferenceEquals(p.Controller, controller));
    }
}
