using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Builds the printed land and its active animation. Each resolved animation grants a
/// separate attack trigger through cleanup (CR 113.2c, 613.1f, 514.2).
/// </summary>
[CardName("Hive of the Eye Tyrant")]
public static class HiveOfTheEyeTyrantFactory
{
    public const string CardName = "Hive of the Eye Tyrant";

    public static Land Create(Player owner) =>
        Create(owner, effects: null, replacements: null);

    public static Land Create(
        Player owner,
        ContinuousEffectsService? effects,
        ReplacementBus? replacements)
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
        // Predicate: enters untapped iff controller controls ≤ 1 OTHER
        // land. Same shape as the ConditionalEntersTappedBinder's
        // "N or more other lands" → tapped form at threshold = 2.
        // ----------------------------------------------------------------
        if (replacements != null)
        {
            replacements.Register(new ConditionalEntersTappedReplacement(
                land,
                entersUntappedIf: (controller, self) =>
                    CountOtherLands(controller, self) <= 1));
        }

        // ----------------------------------------------------------------
        // {T}: Add {B}
        // CR 605.1 — mana ability, no stack.
        // ----------------------------------------------------------------
        land.AddAbility(new ManaAbility(land, owner, ManaCost.Parse("B")));

        // ----------------------------------------------------------------
        // {3}{B}: Until end of turn, this land becomes a 3/3 black
        // Beholder creature with menace and "Whenever this creature
        // attacks, exile target card from defending player's graveyard."
        // It's still a land.
        //
        // CR 602 — ordinary activated ability (uses the stack). Cost =
        // {3}{B}, no tap rider. Resolution registers Layer 4 + Layer 7b
        // continuous effects flagged ExpiresAtEndOfTurn.
        // ----------------------------------------------------------------
        var attackGrant = ManlandBinder.ParseQuotedAttackTrigger(
            "\"Whenever this creature attacks, exile target card from defending player's graveyard.\"")!;
        var animateEffect = Effect.WithContext(
            $"{CardName}: becomes 3/3 black Beholder creature with menace + attack-exile-graveyard trigger until EOT (still a land)",
            rc =>
            {
                var effectsInPlay = ResolvingGame.Effects(rc, effects);
                if (effectsInPlay == null || !rc.SourceIsStillThatPermanent(abilitySource)) return;

                // Layer 4 — add Creature type and Beholder subtype.
                // Printed Land type stays ("it's still a land").
                effectsInPlay.Register(new HiveOfTheEyeTyrantAnimateEffect(abilitySource));

                // Layer 7b — set base P/T 3/3.
                effectsInPlay.Register(new HiveOfTheEyeTyrantBecomesPTEffect(abilitySource, 3, 3));
                effectsInPlay.Register(ColorEffects.BecomesColors(abilitySource, [ManaColor.Black]));
                effectsInPlay.Register(AbilityEffects.Gains(abilitySource, attackGrant));
            });

        land.AddAbility(new ActivatedAbility(
            source: land,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{3}{B}") },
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

/// <summary>
/// Hive of the Eye Tyrant — activated-ability resolution: Layer 4
/// type-adding effect. Adds <see cref="CardType.Creature"/> to the
/// permanent's effective types, plus the <see cref="CardSubtype.Beholder"/>
/// subtype and a Menace keyword marker. Expires at end of turn (CR 514.2).
///
/// CR 613.1c — types are added on top of printed values; the printed
/// <see cref="CardType.Land"/> remains intact, matching the oracle's
/// "It's still a land" rider.
///
/// Menace (CR 702.110) is registered as a keyword marker on the
/// permanent's keyword set — same posture as Inkmoth Nexus' Flying /
/// Infect markers. Combat-blocking enforcement of Menace ("can't be
/// blocked except by two or more creatures") is consulted by the
/// combat-block validator when Menace is present in the effective
/// keyword set.
/// </summary>
public sealed class HiveOfTheEyeTyrantAnimateEffect : ContinuousEffect
{
    private static readonly ContinuousEffectDef Animation = TypeEffects.AnimationRule(
        TypeChange.Add(types: [CardType.Creature], subtypes: [CardSubtype.Beholder]), "Menace");
    private readonly Permanent _target;

    public HiveOfTheEyeTyrantAnimateEffect(Permanent target)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        Tracks(_target);
    }

    /// <summary>The permanent being animated.</summary>
    public Permanent Target => _target;

    public override Layer Layer => Layer.Type;
    internal override ContinuousEffectDef PaymentDefinition => Animation;

    public override Permanent? Source => _target;

    public override bool IsActive() =>
        _target.Zone == Majik.Core.Zones.ZoneType.Battlefield;

    public override bool ExpiresAtEndOfTurn => true;

    public override bool AppliesTo(Creature creature) => AppliesTo((Permanent)creature);

    public override bool AppliesTo(Permanent permanent) =>
        ReferenceEquals(permanent, _target);

    public override void Apply(CreatureCharacteristics chars) =>
        Apply((PermanentCharacteristics)chars);

    public override void Apply(PermanentCharacteristics chars) => TypeEffects.ApplyAnimation(Animation, chars);
}

/// <summary>
/// Hive of the Eye Tyrant — activated-ability resolution: Layer 7b
/// set-base P/T effect recording the 3/3 the manland turns into. Same
/// "Land runtime instance" shim posture as
/// <c>MutavaultBecomesPTEffect</c> and
/// <see cref="PtEffects.AnimatedBasePt"/>:
/// <see cref="ContinuousEffectsService.Compute(Permanent)"/> seeds a
/// plain <see cref="PermanentCharacteristics"/> with no P/T fields, so
/// the effect is registered for layer-system correctness and exposes
/// <see cref="NewPower"/> / <see cref="NewToughness"/> for inspection
/// until <see cref="ContinuousEffectsService.Compute(Permanent)"/> can
/// upgrade the chars row when Layer 4 grants Creature type.
/// </summary>
public sealed class HiveOfTheEyeTyrantBecomesPTEffect : ContinuousEffect
{
    private readonly Permanent _target;

    /// <summary>The base power the target becomes (CR 613.7b).</summary>
    public int NewPower { get; }

    /// <summary>The base toughness the target becomes (CR 613.7b).</summary>
    public int NewToughness { get; }

    public HiveOfTheEyeTyrantBecomesPTEffect(Permanent target, int power, int toughness)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        Tracks(_target);
        NewPower = power;
        NewToughness = toughness;
    }

    public override Layer Layer => Layer.PT_SetBase;

    public override Permanent? Source => _target;

    public override bool IsActive() =>
        _target.Zone == Majik.Core.Zones.ZoneType.Battlefield;

    public override bool ExpiresAtEndOfTurn => true;

    public override bool AppliesTo(Creature creature) => ReferenceEquals(creature, _target);

    public override bool AppliesTo(Permanent permanent) => ReferenceEquals(permanent, _target);

    public override void Apply(CreatureCharacteristics chars)
    {
        chars.Power = NewPower;
        chars.Toughness = NewToughness;
    }

    // No Apply(PermanentCharacteristics) override: the base default
    // dispatches to Apply(CreatureCharacteristics) when the working set is a
    // creature row. ContinuousEffectsService.Compute upgrades an animated
    // Land to a creature row (CR 613.1c) on a Layer-4 Creature grant, so this
    // set-base lands and the animated body surfaces through combat math.

    internal override ContinuousEffect? CloneForSim(
        Permanent clonedSource,
        System.Func<System.Collections.Generic.IReadOnlyList<Majik.Core.Players.Player>>? clonedPlayers)
        => new HiveOfTheEyeTyrantBecomesPTEffect(clonedSource, NewPower, NewToughness);
}
