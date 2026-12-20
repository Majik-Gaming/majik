using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Legacy construction with explicit services for Raging Ravine (Worldwake).
/// Named decks use its generated definition.
///
/// Land. Oracle text (verified against Scryfall 2026-05-29):
///   "This land enters tapped.
///    {T}: Add {R} or {G}.
///    {2}{R}{G}: Until end of turn, this land becomes a 3/3 red and green
///    Elemental creature with \"Whenever this creature attacks, put a
///    +1/+1 counter on it.\" It's still a land."
///
/// Shares the Worldwake / BFZ / OGW manland shape used by
/// <see cref="StirringWildwoodFactory"/> / <see cref="NeedleSpiresFactory"/>:
/// unconditional ETB-tapped (CR 614.1c), two mana abilities (one per
/// colour, CR 605.1), and a {cost}: animate-until-EOT
/// <see cref="ActivatedAbility"/> whose resolution registers a
/// <see cref="TypeEffects.Animation"/> (Layer 4 — add Creature +
/// Elemental subtype) and a <see cref="Majik.Core.Effects.PtEffects.AnimatedBasePt"/>
/// (Layer 7b — set base P/T 3/3), both flagged
/// <see cref="ContinuousEffect.ExpiresAtEndOfTurn"/> so
/// <see cref="ContinuousEffectsService.ExpireEndOfTurn"/> (CR 514.2 cleanup
/// step) lifts the animation.
///
/// CR 113.2c, 613.1f and 514.2. Every resolved animation gives this land a
/// separate attack trigger through cleanup.
/// </summary>
public static class RagingRavineFactory
{
    public const string CardName = "Raging Ravine";

    /// <summary>
    /// Construct Raging Ravine with no <see cref="ContinuousEffectsService"/>,
    /// <see cref="ReplacementBus"/>, or <see cref="TriggerManager"/> wired.
    /// The mana abilities + the animate ability are attached so the card
    /// surface is complete; the layer effects + granted attack trigger are
    /// not registered, and the ETB-tapped replacement is omitted (single-arg
    /// shape-only path, matching the rest of the cycle).
    /// </summary>
    public static Land Create(Player owner) =>
        Create(owner, effects: null, replacements: null, triggers: null);

    /// <summary>
    /// Construct Raging Ravine.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">Continuous-effects service for Layer 4 + Layer
    /// 7b registration of the animate ability. May be null — the ability
    /// still resolves but no continuous effects are recorded.</param>
    /// <param name="replacements">Replacement bus for the unconditional
    /// enters-tapped rider (CR 614.1c). May be null.</param>
    /// <param name="triggers">Trigger manager the granted "Whenever this
    /// creature attacks, put a +1/+1 counter on it" ability is registered
    /// with at animate-resolution. May be null — the trigger is still
    /// attached to the land's ability list but won't fire from the event
    /// bus.</param>
    public static Land Create(
        Player owner,
        ContinuousEffectsService? effects,
        ReplacementBus? replacements,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Non-basic land, no supertype, no printed subtype.
        var land = new Land(CardName, supertypes: null, subtypes: null);
        Permanent abilitySource = land;
        land.SetOwner(owner);
        land.SetController(owner);

        // ----------------------------------------------------------------
        // ETB-tapped restriction (CR 614.1c) — "This land enters tapped."
        // Unconditional; no gate.
        // ----------------------------------------------------------------
        if (replacements != null)
        {
            replacements.Register(new EntersTappedReplacement(land));
        }

        // ----------------------------------------------------------------
        // {T}: Add {R}  /  {T}: Add {G}
        // CR 605.1 — mana abilities do not use the stack. Modelled as two
        // distinct mana abilities (same pattern as Lavaclaw Reaches /
        // Creeping Tar Pit).
        // ----------------------------------------------------------------
        land.AddAbility(new ManaAbility(land, owner, ManaCost.Parse("R")));
        land.AddAbility(new ManaAbility(land, owner, ManaCost.Parse("G")));

        // ----------------------------------------------------------------
        // {2}{R}{G}: Until end of turn, this land becomes a 3/3 red and
        // green Elemental creature with "Whenever this creature attacks,
        // put a +1/+1 counter on it." It's still a land.
        //
        // CR 602 — ordinary activated ability (uses the stack). Resolution
        // registers Layer 4 + Layer 7b continuous effects flagged
        // ExpiresAtEndOfTurn (CR 514.2), and grants the attack trigger.
        // ----------------------------------------------------------------
        var animateEffect = Effect.WithContext(
            $"{CardName}: becomes 3/3 red and green Elemental creature with " +
            "\"Whenever this creature attacks, put a +1/+1 counter on it.\" until EOT (still a land)",
            rc =>
            {
                var effectsInPlay = ResolvingGame.Effects(rc, effects);
                if (effectsInPlay == null || !rc.SourceIsStillThatPermanent(abilitySource)) return;

                // Layer 4 — add Creature type + Elemental subtype. Printed
                // Land type stays ("it's still a land", CR 613.1c).
                effectsInPlay.Register(TypeEffects.Animation(
                    abilitySource,
                    subtypes: new[] { CardSubtype.Elemental }));

                // Layer 7b — set base P/T 3/3.
                effectsInPlay.Register(PtEffects.AnimatedBasePt(abilitySource, 3, 3));

                effectsInPlay.Register(ColorEffects.BecomesColors(abilitySource, [ManaColor.Red, ManaColor.Green]));
                effectsInPlay.Register(AbilityEffects.Gains(abilitySource,
                    GrantedAbility.Triggered(LandAnimationAttackCounterFamily.CounterAttack), untilEndOfTurn: true,
                    ResolvingGame.Triggers(rc, triggers)));
            });

        land.AddAbility(new ActivatedAbility(
            source: land,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{2}{R}{G}") },
            effects: new IEffect[] { animateEffect }));

        return land;
    }
}
