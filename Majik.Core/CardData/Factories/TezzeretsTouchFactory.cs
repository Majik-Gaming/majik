using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Tezzeret's Touch (Aether Revolt, {1}{U}{B}).
///
/// Enchantment — Aura. Oracle text:
///   "Enchant artifact
///    Enchanted artifact is a creature with base power and toughness 5/5
///    in addition to its other types.
///    When enchanted artifact is put into a graveyard, return that card to
///    its owner's hand."
///
/// ## Shape source
/// Card identity (name, {1}{U}{B}, Enchantment — Aura) is loaded from
/// <c>Majik.Core/CardData/Cards/tezzerets-touch.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built through
/// <see cref="CardDefinitionFactory"/> (same posture as
/// <see cref="CombatResearchFactory"/>). The animate body + LTB-return are
/// hand-wired below — the JSON ability schema expresses neither a
/// "becomes a creature with base P/T" continuous effect nor an
/// enchanted-permanent-dies trigger.
///
/// ## Implemented (v1)
/// - Enchantment — Aura at {1}{U}{B}; standard
///   <see cref="AuraSpellDefinitionBuilder"/> cast-time targeting
///   ("Enchant artifact" — CR 702.5b).
/// - <b>Animate body (CR 613)</b>: while the aura is on the battlefield AND
///   attached to an artifact, the enchanted artifact becomes a creature with
///   base power and toughness 5/5 in addition to its other types. Modeled as
///   a pair of aura-aware continuous effects gated on the aura's
///   <see cref="Permanent.AttachedTo"/> slot:
///     - <see cref="AuraAnimateArtifactEffect"/> — Layer 4 (CR 613.1c): adds
///       <see cref="CardType.Creature"/> on top of the artifact's printed
///       types ("in addition to its other types" — the Artifact type is
///       preserved). The Layer-4 Creature grant drives
///       <see cref="ContinuousEffectsService"/>'s creature-row upgrade so the
///       artifact gets a P/T row to receive the set-base below.
///     - <see cref="Majik.Core.Effects.PtEffects.AuraSetBasePt"/> — Layer 7b (CR 613.4b): sets the
///       enchanted artifact's base power/toughness to 5/5.
///   Both read <see cref="Permanent.AttachedTo"/> dynamically (no fixed
///   target), are registered through the card build context while the Aura is
///   on the battlefield, and do not end at end of turn.
/// - <b>LTB return (CR 603.6b / 700.4)</b>: "When enchanted artifact is put
///   into a graveyard, return that card to its owner's hand." A
///   <see cref="TriggeredAbility"/> watches <see cref="CardMovedEvent"/> for
///   the currently/last-enchanted artifact entering the graveyard
///   (ToZone == Graveyard). On resolution the bearer card is moved from its
///   owner's graveyard to its owner's hand. Each firing retains the bearer it saw immediately
///   before the move (CR 603.10a).
/// </summary>
[CardName("Tezzeret's Touch")]
public sealed class TezzeretsTouchFactory
{
    public const string CardName = "Tezzeret's Touch";

    /// <summary>CR 613.7b — the base power the enchanted artifact becomes.</summary>
    public const int BasePower = 5;

    /// <summary>CR 613.7b — the base toughness the enchanted artifact becomes.</summary>
    public const int BaseToughness = 5;

    public static readonly IReadOnlyList<string> OracleText = new[]
    {
        "Enchant artifact",
        "Enchanted artifact is a creature with base power and toughness 5/5 " +
            "in addition to its other types.",
        "When enchanted artifact is put into a graveyard, return that card " +
            "to its owner's hand.",
    };

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("tezzerets-touch");

    /// <summary>
    /// The card as a game builds it: "Enchanted artifact is a creature with
    /// base power and toughness 5/5 in addition to its other types" is
    /// registered while the Aura is on the battlefield (CR 611.3a): Layer 4
    /// adds Creature (CR 613.1d, 205.1b) and Layer 7b sets 5/5 (CR 613.4b).
    /// </summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source => new AuraAnimateArtifactEffect(source));
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            PtEffects.AuraSetBasePt(source, BasePower, BaseToughness));
        return card;
    }

    /// <summary>The printed card with its own "is put into a graveyard" trigger.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Enchantment)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // -----------------------------------------------------------------
        // LTB return — "When enchanted artifact is put into a graveyard,
        // return that card to its owner's hand." (CR 603.6b / 700.4)
        //
        // Latch the last-known bearer for the resolving effect: the aura is
        // unattached once the artifact has left (CR 603.10a).
        // -----------------------------------------------------------------
        var ltbCondition = Triggers.OnLeavesBattlefield((e, ability) =>
        {
            if (e.FromZone != ZoneType.Battlefield || e.ToZone != ZoneType.Graveyard) return false;
            if (!e.LeftWithAttached(abilitySource)) return false;
            if (e.ArrivedCard is Card named) (ability as TriggeredAbility)?.SetTriggeringObject(named);
            return true;
        });

        var ltbEffect = Effect.WithContext(
            $"{CardName} — return enchanted artifact to its owner's hand",
            rc =>
            {
                // CR 400.7 — a card that has left the graveyard is a new object.
                if (rc.TriggeringObject is { Card: var named } && !rc.TriggeringCardIsStillThatCard(named, ZoneType.Graveyard))
                    return;
                ReturnToOwnersHand(rc.TriggeringObject?.Card ?? abilitySource.AttachedTo, ResolvingGame.Zones(rc, null));
            });

        var ltbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: ltbCondition,
            effects: new IEffect[] { ltbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(ltbTrigger);

        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Tezzeret's Touch.
    /// "Enchant artifact" (CR 702.5b) makes any artifact a legal target.
    /// CR 303.4f — on resolve, the aura enters the battlefield already
    /// attached to the chosen target.
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target artifact",
            battlefield: battlefield,
            predicate: p => p != null && CurrentCharacteristics.HasType(p, CardType.Artifact));
    }

    /// <summary>
    /// Return helper: move <paramref name="bearer"/> (the artifact card that
    /// was put into a graveyard) from its owner's graveyard to its owner's
    /// hand (CR 700.4 — "that card" is the physical card now in the
    /// graveyard). No-op if the bearer is unknown or no longer in a graveyard
    /// (CR 603.10c — the object may have moved before the return resolves).
    /// </summary>
    private static void ReturnToOwnersHand(ICard? bearer, ZoneService? zoneService)
    {
        if (bearer == null) return;
        if (bearer.Zone != ZoneType.Graveyard) return;

        var graveOwner = bearer.Owner ?? bearer.Controller;
        if (graveOwner == null) return;

        if (zoneService != null)
        {
            zoneService.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Hand, graveOwner);
        }
        else
        {
            graveOwner.Zones.Graveyard.RemoveCard(bearer);
            graveOwner.Zones.Hand.AddCard(bearer);
            bearer.SetZone(ZoneType.Hand);
        }
    }
}

/// <summary>
/// CR 613.1c — Layer 4 type-adding effect for Tezzeret's Touch. While the
/// aura is on the battlefield AND attached to an artifact, the enchanted
/// artifact gains <see cref="CardType.Creature"/> in addition to its other
/// types ("the Artifact type is preserved"). Reads the aura's
/// <see cref="Permanent.AttachedTo"/> slot dynamically; does NOT expire at
/// end of turn (the static body persists while attached). The Layer-4
/// Creature grant drives <see cref="ContinuousEffectsService"/>'s creature-row
/// upgrade so <see cref="Majik.Core.Effects.PtEffects.AuraSetBasePt"/> has a P/T row to land on.
/// </summary>
public sealed class AuraAnimateArtifactEffect : StaticAbilityEffect
{
    private static readonly ContinuousEffectDef Animation = ContinuousEffectDef.Of(Selector.AttachedTo,
        new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])));
    private readonly Permanent _aura;

    public AuraAnimateArtifactEffect(Permanent aura)
    {
        _aura = aura ?? throw new ArgumentNullException(nameof(aura));
    }

    public override Layer Layer => Layer.Type;
    internal override ContinuousEffectDef PaymentDefinition => Animation;

    public override Permanent? Source => _aura;

    public override bool IsActive() =>
        _aura.Zone == ZoneType.Battlefield
        && _aura.AttachedTo != null
        && _aura.AttachedTo.Zone == ZoneType.Battlefield;

    public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);

    public override bool AppliesTo(Permanent permanent) =>
        _aura.AttachedTo != null && ReferenceEquals(permanent, _aura.AttachedTo);

    public override void Apply(CreatureCharacteristics chars) =>
        Apply((PermanentCharacteristics)chars);

    public override void Apply(PermanentCharacteristics chars) => TypeEffects.ApplyAnimation(Animation, chars);
}
