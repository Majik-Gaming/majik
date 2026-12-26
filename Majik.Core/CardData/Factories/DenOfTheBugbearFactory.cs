using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Builds the printed land and its active animation. Each resolved animation grants a
/// separate attack trigger through cleanup (CR 113.2c, 613.1f, 514.2).
/// </summary>
[CardName("Den of the Bugbear")]
public static class DenOfTheBugbearFactory
{
    public const string CardName = "Den of the Bugbear";
    public const int AnimatedPower = 3;
    public const int AnimatedToughness = 2;
    public const int TokenPower = 1;
    public const int TokenToughness = 1;

    public static Land Create(Player owner) =>
        Create(owner, effects: null, replacements: null, triggers: null);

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
        // Conditional ETB-tapped (CR 614.1c) — "If you control two or
        // more other lands, this land enters tapped."
        // Predicate: enters untapped iff controller controls <= 1 OTHER
        // land. Same shape as HiveOfTheEyeTyrantFactory.
        // ----------------------------------------------------------------
        if (replacements != null)
        {
            replacements.Register(new ConditionalEntersTappedReplacement(
                land,
                entersUntappedIf: (controller, self) =>
                    CountOtherLands(controller, self) <= 1));
        }

        // ----------------------------------------------------------------
        // {T}: Add {R}
        // CR 605.1 — mana ability, no stack.
        // ----------------------------------------------------------------
        land.AddAbility(new ManaAbility(land, owner, ManaCost.Parse("R")));

        // ----------------------------------------------------------------
        // {3}{R}: Until end of turn, this land becomes a 3/2 red Goblin
        // creature with "Whenever this creature attacks, create a 1/1 red
        // Goblin creature token that's tapped and attacking." It's still a
        // land.
        //
        // CR 602 — ordinary activated ability (uses the stack). Cost =
        // {3}{R}, no tap rider. Resolution registers Layer 4 + Layer 7b
        // continuous effects flagged ExpiresAtEndOfTurn.
        // ----------------------------------------------------------------
        var attackGrant = ManlandBinder.ParseQuotedAttackTrigger(
            "\"Whenever this creature attacks, create a 1/1 red Goblin creature token that's tapped and attacking.\"")!;
        var animateEffect = Effect.WithContext(
            $"{CardName}: becomes {AnimatedPower}/{AnimatedToughness} red Goblin creature with attack-token trigger until EOT (still a land)",
            rc =>
            {
                var effectsInPlay = ResolvingGame.Effects(rc, effects);
                if (effectsInPlay == null || !rc.SourceIsStillThatPermanent(abilitySource)) return;

                // Layer 4 — add Creature type + Goblin subtype. No printed
                // keywords on the animated body. Printed Land type stays
                // ("it's still a land", CR 613.1c).
                effectsInPlay.Register(TypeEffects.Animation(
                    abilitySource,
                    subtypes: new[] { CardSubtype.Goblin }));

                // Layer 7b — set base P/T 3/2.
                effectsInPlay.Register(PtEffects.AnimatedBasePt(
                    abilitySource, AnimatedPower, AnimatedToughness));
                effectsInPlay.Register(ColorEffects.BecomesColors(abilitySource, [ManaColor.Red]));
                effectsInPlay.Register(AbilityEffects.Gains(abilitySource, attackGrant, untilEndOfTurn: true,
                    ResolvingGame.Triggers(rc, triggers)));
            });

        land.AddAbility(new ActivatedAbility(
            source: land,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{3}{R}") },
            effects: new IEffect[] { animateEffect }));

        return land;
    }

    /// <summary>
    /// CR 614 helper — count lands the controller controls excluding the
    /// candidate <paramref name="self"/>. Used by the conditional ETB-
    /// tapped predicate ("two or more OTHER lands").
    /// </summary>
    private static int CountOtherLands(Player controller, ICard self) =>
        BattlefieldGroupGatherer.ControlledBy(controller)
            .Count(c => !ReferenceEquals(c, self) && CurrentCharacteristics.HasType(c, CardType.Land));
}
