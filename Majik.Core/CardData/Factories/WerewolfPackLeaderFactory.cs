using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Werewolf Pack Leader (Innistrad: Midnight Hunt,
/// {G}{G}).
///
/// Creature — Human Werewolf 3/3. Oracle text (verified against Scryfall
/// 2026-05-29):
///   "Pack tactics — Whenever Werewolf Pack Leader attacks, if you attacked
///    with creatures with total power 6 or greater this combat, draw a card.
///    {3}{G}: Until end of turn, Werewolf Pack Leader has base power and
///    toughness 5/3, gains trample, and isn't a Human."
///
/// The base card shape (name / Creature — Human Werewolf / {G}{G} / 3/3) is
/// materialised from the embedded JSON definition (<c>werewolf-pack-leader.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>; the two abilities are layered on
/// here because the JSON <c>AbilityDefinition</c> schema models neither an
/// intervening-if attack trigger nor a multi-clause animate ability yet (same
/// posture as <see cref="ArdentPleaFactory"/> / <see cref="RestlessSpireFactory"/>).
///
/// ## Implemented (v1)
/// - <b>3/3 Creature — Human Werewolf</b> at printed cost {G}{G}.
/// - <b>Pack tactics attack trigger (CR 508.3a, 603.4)</b>: a typed
///   <see cref="TriggeredAbilityDef"/> whose intervening "if" is
///   <see cref="ConditionDef.AttackedWithTotalPower"/>, the total power of the
///   declaration that made the firing.
/// - <b>{3}{G}: become base 5/3, gain trample, isn't a Human until EOT</b>
///   (CR 602 ordinary activated ability) — wired as an
///   <see cref="ActivatedAbility"/> with a <see cref="ManaCostCost"/> of
///   <c>{3}{G}</c>. Resolution registers three end-of-turn-expirable continuous
///   effects against the supplied <see cref="ContinuousEffectsService"/>:
///     - Layer 7b (<see cref="Majik.Core.Effects.PtEffects.BecomesPtUntilEndOfTurn"/>) — set-base P/T
///       5/3 (CR 613.7b). Werewolf Pack Leader already has the Creature row, so
///       this surfaces directly through
///       <see cref="ContinuousEffectsService.Compute(Permanent)"/> (unlike the
///       manland animate shims).
///     - Layer 6 (<see cref="AbilityEffects.GrantUntilEndOfTurn"/>) — gains
///       Trample (CR 702.19).
///     - Layer 4 (<see cref="RemoveSubtypeUntilEndOfTurnEffect"/>) — removes the
///       Human subtype ("isn't a Human", CR 613.1d / CR 205.3). The Werewolf
///       subtype is left intact.
///   All three carry <see cref="ContinuousEffect.ExpiresAtEndOfTurn"/> = true so
///   <see cref="ContinuousEffectsService.ExpireEndOfTurn"/> (CR 514.2 cleanup
///   step) lifts the animation.
///
/// ## Wiring overloads
/// - <see cref="Create(Player)"/> — both abilities attached; the activate body
///   is a no-op (no effects service).
/// - <see cref="Create(Player, ContinuousEffectsService?)"/> — wires the
///   continuous-effects service so the activate ability registers its layer
///   effects.
/// - <see cref="Create(Player, TriggerManager?, ContinuousEffectsService?)"/> —
///   also registers the attack trigger.
/// </summary>
[CardName("Werewolf Pack Leader")]
public static class WerewolfPackLeaderFactory
{
    public const string CardName = "Werewolf Pack Leader";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "werewolf-pack-leader";

    /// <summary>Pack-tactics total-power threshold (CR 603.4 intervening-if).</summary>
    public const int PackTacticsThreshold = 6;

    /// <summary>Base power the {3}{G} ability sets until end of turn.</summary>
    public const int AnimatedPower = 5;

    /// <summary>Base toughness the {3}{G} ability sets until end of turn.</summary>
    public const int AnimatedToughness = 3;

    /// <summary>
    /// Single-arg dispatcher path (used by <see cref="NamedCardFactory"/>).
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null, effects: null);

    /// <summary>
    /// Wire the continuous-effects service (so the activate ability registers
    /// its layer effects).
    /// </summary>
    public static Creature Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner, triggers: null, effects: effects);

    /// <summary>
    /// Fully-wired construction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">TriggerManager to register the pack-tactics attack
    /// trigger against. May be null — the trigger is still attached to the card
    /// shape.</param>
    /// <param name="effects">Continuous-effects service for the {3}{G} ability's
    /// Layer 7b / Layer 6 / Layer 4 registration. May be null — the ability
    /// still resolves but no continuous effect is recorded.</param>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers,
        ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape (name / Creature — Human Werewolf / {G}{G} / 3/3) from the
        // embedded JSON.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var built = CardDefinitionFactory.Build(definition, owner);
        if (built is not Creature card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as a Creature but got "
                + $"'{built.GetType().Name}'.");
        }
        Permanent abilitySource = card;

        // Pack tactics (CR 508.3a, 603.4): the "if" reads the declaration's total from the firing.
        var packTacticsTrigger = new TriggeredAbilityDef(
            new TriggerDef.AttacksSelf(),
            new EffectDef.Draw(new QuantityDef.Fixed(1)))
        {
            Word = "Pack tactics",
            If = new ConditionDef.AttackedWithTotalPower(PackTacticsThreshold),
        }.Build(card, owner);

        card.AddAbility(packTacticsTrigger);
        triggers?.RegisterTriggeredAbility(packTacticsTrigger);

        // ----------------------------------------------------------------
        // {3}{G}: Until end of turn, Werewolf Pack Leader has base power and
        // toughness 5/3, gains trample, and isn't a Human.
        //
        // CR 602 — ordinary activated ability (uses the stack). Cost = {3}{G},
        // no tap. Resolution registers three EOT-expirable continuous effects.
        // ----------------------------------------------------------------
        var animateEffect = Effect.WithContext(
            $"{CardName}: base P/T {AnimatedPower}/{AnimatedToughness}, gains trample, "
            + "isn't a Human until EOT",
            rc =>
            {
                var effectsInPlay = ResolvingGame.Effects(rc, effects);
                if (effectsInPlay == null) return; // no service wired — shape-only path

                // Layer 7b — set base P/T 5/3 (CR 613.7b).
                effectsInPlay.Register(PtEffects.BecomesPtUntilEndOfTurn(
                    abilitySource, AnimatedPower, AnimatedToughness));

                // Layer 6 — gains trample (CR 702.19).
                effectsInPlay.Register(AbilityEffects.GrantUntilEndOfTurn(abilitySource, "Trample"));

                // Layer 4 — isn't a Human (CR 613.1d / CR 205.3). Werewolf
                // subtype is left intact.
                effectsInPlay.Register(new RemoveSubtypeUntilEndOfTurnEffect(
                    abilitySource, CardSubtype.Human));
            });

        card.AddAbility(new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{3}{G}") },
            effects: new IEffect[] { animateEffect }));

        return card;
    }
}

/// <summary>
/// CR 613.1d / CR 205.3 — Layer 4 subtype-removing effect that strips a single
/// named subtype from a specific permanent until end of turn (CR 514.2).
/// Counterpart of <see cref="TypeEffects.SetLandTypes"/> (which rewrites a whole
/// category) for the "isn't a [subtype]" rider where only one subtype is
/// removed and the rest are preserved. Werewolf Pack Leader's "{3}{G}: … isn't
/// a Human" is the canonical caller — only the Human subtype is removed; the
/// Werewolf subtype stays.
/// </summary>
public sealed class RemoveSubtypeUntilEndOfTurnEffect : ContinuousEffect
{
    private readonly Permanent _target;
    private readonly CardSubtype _subtype;
    private readonly ContinuousEffectDef _change;

    public RemoveSubtypeUntilEndOfTurnEffect(Permanent target, CardSubtype subtype)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        Tracks(_target);
        _subtype = subtype;
        _change = TypeEffects.AnimationRule(TypeChange.Remove(subtypes: [subtype]));
    }

    /// <summary>The subtype removed by this effect.</summary>
    public CardSubtype Subtype => _subtype;

    public override Layer Layer => Layer.Type;
    internal override ContinuousEffectDef PaymentDefinition => _change;

    public override Permanent? Source => _target;

    public override bool ExpiresAtEndOfTurn => true;

    public override bool IsActive() =>
        _target.Zone == Majik.Core.Zones.ZoneType.Battlefield;

    public override bool AppliesTo(Creature creature) => ReferenceEquals(creature, _target);

    public override bool AppliesTo(Permanent permanent) => ReferenceEquals(permanent, _target);

    public override void Apply(CreatureCharacteristics chars) =>
        Apply((PermanentCharacteristics)chars);

    public override void Apply(PermanentCharacteristics chars) => TypeEffects.ApplyAnimation(_change, chars);
}
