using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Payments;

/// <summary>#5798 — why a mana ability is tracked through a payment
/// (<see cref="ManaPaymentState.NeedsTracking"/>). The first three name what an
/// ability costs when that is life, damage to you or energy alone: such an
/// ability is order-free (<see cref="ManaPaymentState.IsOrderFree"/>).</summary>
internal enum OrderedReason
{
    None,
    PaidLife,
    DamageToYou,
    PaidEnergy,
    ManaPrice,
    CostComponent,
    Counter,
    SacrificeOrDiscard,
    Opaque,
    Repeatable,
    ReadsPaymentState,
}

/// <summary>Resources that remain during CR 601.2g-h. Advancing a payment changes
/// this snapshot and returns the exact choice to apply during the live activation.</summary>
internal sealed record ManaPaymentState(Player Payer, ManaPool Pool, int Life, int Energy)
{
    public ImmutableHashSet<ICard> Tapped { get; private init; } = ImmutableHashSet<ICard>.Empty;
    public ImmutableHashSet<ICard> Unavailable { get; private init; } = ImmutableHashSet<ICard>.Empty;
    // An opaque cost reserves its source for the whole sequence, but the
    // source can still be a witness on the projected battlefield.
    public ImmutableHashSet<ICard> ReservedByOpaqueCost { get; private init; } = ImmutableHashSet<ICard>.Empty;
    // A tap cost also checks Tapped. A tapped permanent can still be sacrificed
    // or used by an ability with no tap cost (CR 601.2g, 701.21a, 701.43a).
    internal bool IsUnavailable(ICard source) =>
        source is Permanent { IsPhasedOut: true } || Unavailable.Contains(source) || ReservedByOpaqueCost.Contains(source);
    public ImmutableDictionary<(ICard, CounterType), int> CounterChanges { get; private init; } =
        ImmutableDictionary<(ICard, CounterType), int>.Empty;
    public ImmutableHashSet<(ICard, string)> UsedThisTurn { get; private init; } =
        ImmutableHashSet<(ICard, string)>.Empty;
    private int DirectDamage { get; init; }
    public int Damage => DirectDamage + RiderDamage;
    private int RiderDamage { get; init; }
    internal ImmutableArray<PaymentDamagePath> DamagePaths { get; private init; } = [PaymentDamagePath.Opening];
    internal bool UncertainDamage { get; private init; }
    /// <summary>#5903 — the part of <see cref="Damage"/> that is dealt after
    /// every payment <see cref="PaysLifeAhead"/> still to come
    /// (<see cref="DecidedAhead"/>).</summary>
    private int Owed { get; init; }
    public bool HasPaidResource { get; private init; }
    internal bool HasUnprojectedMana { get; private init; }

    public static ManaPaymentState Start(Player payer, ManaPool? pool = null) =>
        new(payer, pool ?? payer.ManaPool, payer.LifeTotal, payer.EnergyCounters);

    internal bool KeepsControlledRead(Permanent source, ObjectFilter filter)
    {
        if (!ReservedByOpaqueCost.IsEmpty) return false;
        var changes = PaymentReadInputs.None;
        if (!Tapped.IsEmpty) changes |= PaymentReadInputs.Tapped;
        if (!CounterChanges.IsEmpty) changes |= PaymentReadInputs.Counters;
        if (HasUnprojectedMana || !Pool.Equals(Payer.ManaPool)) changes |= PaymentReadInputs.UnspentMana;
        if (Life - Damage != Payer.LifeTotal || UncertainDamage || DamagePaths.Any(path => path.LifeLost != RiderDamage))
            changes |= PaymentReadInputs.Life;
        var counterWrites = CounterChanges.Keys.Aggregate(CharacteristicSet.None, (writes, entry) =>
            writes | PaymentCharacteristicStability.CounterWrites(entry.Item2));
        return PaymentCharacteristicStability.IsFixed(Payer, filter.Reads | CharacteristicSet.Controller, changes,
            departures: Unavailable, selection: (ViewSelector)Selector.Permanents(filter & ObjectFilter.YouControl),
            reader: source, counterWrites: counterWrites);
    }

    internal static ManaRead<bool>? CreaturePowerCondition(IManaAbility ability) =>
        BaseAbility(ability) is ManaAbility
        {
            OutputRead: null,
            ConditionRead: { ControlledPermanent: ObjectFilter.And(
                ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.PowerCompared) } condition,
        } && ability.TapsAsCost && ManaPaymentResolver.IsFree(ability) ? condition : null;

    internal ManaPaymentState WithTap(ICard card) => this with { Tapped = Tapped.Add(card) };

    /// <summary>Null keeps the live characteristic lookup when the prefix cannot change it.</summary>
    internal ManaCharacteristics? CharacteristicView(Sublayer through, bool needsBoardFacts,
        bool intrinsicLandManaOnly = false, CardSubtype? intrinsicSubtype = null, Permanent? intrinsicSource = null)
    {
        if (Payer.Game is not { } game || Tapped.IsEmpty && Unavailable.IsEmpty && CounterChanges.IsEmpty
            && Damage == 0 && Life == Payer.LifeTotal && Pool.Equals(Payer.ManaPool)) return null;
        if (!needsBoardFacts && !HasTypeEffects(Payer, intrinsicLandManaOnly, intrinsicSubtype: intrinsicSubtype,
            intrinsicSource: intrinsicSource)) return null;

        return LegacyBoard.DuringManaPayment(game, this, through);
    }

    // One position asks for the same rows once for each output of a card that takes a material.
    private ManaCharacteristics? MaterialView(Sublayer through)
    {
        if (_materialView is not { } kept || !ReferenceEquals(kept.Of, this) || kept.Through != through)
            _materialView = kept = new(this, through, CharacteristicView(through, needsBoardFacts: true));
        return kept.View;
    }

    private KeptView? _materialView;

    // The copy of a state keeps the reference, so the view names the state it belongs to. It is no part of a state's value.
    private sealed class KeptView(ManaPaymentState of, Sublayer through, ManaCharacteristics? view)
    {
        internal ManaPaymentState Of { get; } = of;
        internal Sublayer Through { get; } = through;
        internal ManaCharacteristics? View { get; } = view;
        public override bool Equals(object? obj) => obj is KeptView;
        public override int GetHashCode() => 0;
    }

    internal static bool HasTypeEffects(Player payer, bool intrinsicLandManaOnly = false,
        IReadOnlySet<ICard>? knownDepartures = null, CardSubtype? intrinsicSubtype = null, Permanent? intrinsicSource = null)
    {
        if (payer.Game is not { } game) return false;
        var effects = game.Services.Effects.RegisteredEffects;
        for (var i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (effect.Layer > Layer.Type || !effect.ChangesCharacteristics) continue;
            if (effect.StaticAbilityOf?.Zone is ZoneType.Hand or ZoneType.Library) continue;
            if (intrinsicLandManaOnly && PreservesIntrinsicLandMana(effect, intrinsicSubtype)) continue;
            // CR 605.3a, 613.2a. A fixed copy of another object cannot change
            // this land's intrinsic mana. Any other writer that can do so
            // still requires a projection, with all its selector dependencies.
            if (intrinsicSource is not null && effect is DefinedEffect { Anchor: { } anchor, Copy.IsLocalTokenSnapshot: true }
                && !ReferenceEquals(anchor, intrinsicSource)) continue;
            if (knownDepartures is not null && UnchangedDuringPayment(effect, knownDepartures)) continue;
            if (effect.StaticAbilityOf is { IsPresentOnBattlefield: true } || effect.IsLive()) return true;
        }
        return false;
    }

    internal static bool UnchangedDuringPayment(ContinuousEffect effect, IReadOnlySet<ICard> departures, bool stableTypes = false)
    {
        // CR 601.2g, 613. A fixed change to one object, or a static land grant
        // that reads only Land and control, cannot see taps, counters or resources.
        // If their surviving recipients keep the same characteristics, the caller
        // can group their taps while the later read still sees who has left.
        if (effect is not IDefinedEffect { Def: var definition } data
            || definition.Duration is DurationDef.Conditional conditional
                && conditional.Conditions.Any(term => term.State != DurationState.OnBattlefield))
            return false;
        var fixedSelection = effect switch
        {
            DefinedEffect => definition.Affects == Selector.Source,
            DefinedStaticEffect { Grant: null, SelfGrant: null } =>
                definition.Affects is ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter }
                && (ReadsOnlyLandTypeAndControl(filter) || stableTypes && filter is ObjectFilter.HasCardType),
            _ => false,
        };
        if (!fixedSelection) return false;
        foreach (var part in definition.Parts)
            if (part.Sublayer <= Sublayer.Type && part is not (LayerPart.Type or LayerPart.Control))
                return false;
        if (effect is DefinedEffect { Grant: null } && data.Anchor is { } recipient && departures.Contains(recipient))
            return true; // The writer's only recipient leaves, along with any effect on it.
        return departures.Count == 0 || !(data.Anchor is { } anchor && departures.Contains(anchor)
            || effect.RequiredAbility is { } requirement && departures.Contains(requirement.Card)
            || effect.TrackedCards.Any(departures.Contains)
            || (effect is DefinedEffect resolved
                ? resolved.Condition?.DependsOnDepartureOf(departures) is true
                : definition.Duration is DurationDef.Conditional));
    }

    /// <summary>CR 605.3a, 613. Surviving type and control effects stay fixed when their
    /// sources, recipients and relevant inputs survive the declared activation costs.</summary>
    internal static TapOrder TypePaymentOrder(Player payer, IReadOnlySet<ICard> departures, IReadOnlySet<ICard>? counters,
        IEnumerable<IManaAbility>? possibleActivations = null, ISet<object?>? distinguished = null)
    {
        var changes = PaymentCharacteristicStability.TapChanges | PaymentReadInputs.Life;
        if (counters is { Count: > 0 }) changes |= PaymentReadInputs.Counters;
        // CR 613. A known departure can leave the early layers fixed even
        // when the selectors are more than simple type and control tests.
        if (!StableTypeEffects(payer, departures, counters)
            && !PaymentCharacteristicStability.IsFixed(payer, PaymentCharacteristicStability.EarlyCharacteristics,
                changes, departures: departures)) return TapOrder.Distinct;
        return payer.Game?.Services.Triggers.PaymentTapOrder(payer, departures, changes, possibleActivations, distinguished)
            ?? TapOrder.Free;
    }

    private static bool StableTypeEffects(Player payer, IReadOnlySet<ICard> departures, IReadOnlySet<ICard>? counters) =>
        HasIndependentTypeEffects(payer, departures, counters)
        || departures.Count > 0 && PaymentCharacteristicStability.IsFixed(payer,
            CharacteristicSet.Controller | CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes,
            PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana | PaymentReadInputs.Life
                | (counters is { Count: > 0 } ? PaymentReadInputs.Counters : PaymentReadInputs.None),
            departures: departures);

    private static bool HasIndependentTypeEffects(Player payer, IReadOnlySet<ICard> departures, IReadOnlySet<ICard>? counters)
    {
        if (payer.Game is not { } game) return true;
        foreach (var effect in game.Services.Effects.RegisteredEffects)
        {
            if (!effect.ChangesCharacteristics || effect.Layer > Layer.Type) continue;
            if (effect.StaticAbilityOf?.Zone is ZoneType.Hand or ZoneType.Library) continue;
            if (effect.StaticAbilityOf is { } source && !source.IsPresentOnBattlefield && !effect.IsLive()) continue;
            var data = effect as IDefinedEffect;
            var definition = data?.Def ?? effect.PaymentDefinition;
            if (definition is null)
            {
                if (effect.IsLive() || effect.StaticAbilityOf is { IsPresentOnBattlefield: true }) return false;
                continue;
            }
            var sourceCard = effect.StaticAbilityOf ?? data?.Anchor ?? effect.Source;
            var recipient = definition.Affects switch
            {
                SourceSelector => effect.PaymentRecipient ?? sourceCard,
                AttachedToSelector => sourceCard?.AttachedTo,
                _ => null,
            };
            if (effect is DefinedStaticEffect { Grant.While: not null } or DefinedStaticEffect { SelfGrant: not null }
                || !Independent(definition, sourceCard, recipient, (effect as DefinedEffect)?.Condition)) return false;
            if (departures.Count != 0 && !UnchangedDuringPayment(effect, departures)
                && (definition.Affects is not AttachedToSelector { Filter: ObjectFilter.AnyObject }
                    || sourceCard is null || departures.Contains(sourceCard)
                    || effect.RequiredAbility is { } requirement && departures.Contains(requirement.Card)
                    || effect.TrackedCards.Any(card => departures.Contains(card) && !ReferenceEquals(card, recipient))
                    || definition.Duration is DurationDef.Conditional))
                return false;
        }
        return true;

        bool Independent(ContinuousEffectDef definition, ICard? source, ICard? recipient, BoundDuration? bound)
        {
            if (definition.Duration is DurationDef.Conditional duration &&
                duration.Conditions.Any(term => term.State is DurationState.Tapped or DurationState.PowerAtMostOther
                    || counters is not null && term.State == DurationState.HasCounter
                        && (bound is null || bound.DependsOnCountersOf(counters)))) return false;
            var filter = definition.Affects switch
            {
                SourceSelector self => self.Filter,
                AttachedToSelector attached => attached.Filter,
                ZoneSelector zone => zone.Filter,
                _ => null,
            };
            if (filter is null) return false;
            var inputs = ManaRead.InputsOf(filter);
            if ((inputs & (PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana)) != 0
                || counters is not null && (inputs & PaymentReadInputs.Counters) != 0
                    && (source is null || recipient is null || CounterReadsOtherObjects(filter)
                        || counters.Contains(source) || counters.Contains(recipient)))
                return false;
            foreach (var part in definition.Parts)
            {
                if (part.Sublayer > Sublayer.Type) continue;
                if (part is LayerPart.Copy copy)
                {
                    foreach (var ability in copy.Spec.Values.Abilities)
                        if (ability.Def is AbilityDef.Static effect && !Independent(effect.Effect, null, null, null)) return false;
                }
                if (part is not (LayerPart.Copy or LayerPart.Control or LayerPart.Type)) return false;
            }
            return true;
        }
    }

    private static bool CounterReadsOtherObjects(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var first, var second) => CounterReadsOtherObjects(first) || CounterReadsOtherObjects(second),
        ObjectFilter.Or(var first, var second) => CounterReadsOtherObjects(first) || CounterReadsOtherObjects(second),
        ObjectFilter.Not(var inner) => CounterReadsOtherObjects(inner),
        ObjectFilter.ReadAs(_, var inner) => CounterReadsOtherObjects(inner),
        ObjectFilter.WithAttached(var inner) => (ManaRead.InputsOf(inner) & PaymentReadInputs.Counters) != 0,
        ObjectFilter.YouControlOne(var inner) => (ManaRead.InputsOf(inner) & PaymentReadInputs.Counters) != 0,
        ObjectFilter.YouControlSeveral(_, var inner) => (ManaRead.InputsOf(inner) & PaymentReadInputs.Counters) != 0,
        ObjectFilter.AnyOnTheBattlefield(var inner) => (ManaRead.InputsOf(inner) & PaymentReadInputs.Counters) != 0,
        _ => false,
    };

    private static bool ReadsOnlyLandTypeAndControl(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent
            or ObjectFilter.HasCardType { Type: CardType.Land } => true,
        ObjectFilter.And(var left, var right) => ReadsOnlyLandTypeAndControl(left) && ReadsOnlyLandTypeAndControl(right),
        ObjectFilter.Or(var left, var right) => ReadsOnlyLandTypeAndControl(left) && ReadsOnlyLandTypeAndControl(right),
        ObjectFilter.Not(var inner) => ReadsOnlyLandTypeAndControl(inner),
        _ => false,
    };

    private static bool PreservesIntrinsicLandMana(ContinuousEffect effect, CardSubtype? intrinsicSubtype)
    {
        if (effect.Layer != Layer.Type) return false;
        var definition = (effect as IDefinedEffect)?.Def ?? effect.PaymentDefinition;
        if (definition is null) return effect.PreservesIntrinsicLandMana;
        // Bypass the pass only when every early writer preserves these fields. A creature-only
        // change may still affect the selector of another effect that writes land types or control.
        foreach (var part in definition.Parts)
            if (part.Sublayer <= Sublayer.Type
                && (part is not LayerPart.Type type || !type.Change.PreservesIntrinsicLandMana(intrinsicSubtype))) return false;
        return true;
    }

    public static IManaAbility BaseAbility(IManaAbility ability) =>
        ability switch
        {
            ProjectedManaAbility projected => BaseAbility(projected.Ability),
            DampingSphereCappedManaAbility capped => BaseAbility(capped.Inner),
            _ => ability,
        };

    internal static ISacrificeChoiceCost? SacrificeOf(IManaAbility ability) =>
        (BaseAbility(ability) as ManaAbility)?.SacrificeChoiceCost ?? ability.ExtraCost?.Component as ISacrificeChoiceCost;

    internal static object? ChoiceCostOf(IManaAbility ability) =>
        SacrificeOf(ability) ?? (object?)ability.ExtraCost?.Component;

    private static void BindChoice(object? component, IManaAbility ability, Player payer)
    {
        CostWithSource.Bind(component, ability.Source as ICard);
        if (component is IObjectSelectionCost selected) selected.Selection.Bind(payer, ability.Source as ICard);
    }

    internal static ObjectPayment.Part? CardChoiceOf(IManaAbility ability, Player payer)
    {
        var component = ChoiceCostOf(ability);
        BindChoice(component, ability, payer);
        return ObjectPayment.Describe(component, payer);
    }

    internal static void ApplyChoice(IManaAbility ability, IReadOnlyList<ICard>? objects)
    {
        if (ability.ExtraCost?.Component is ITapChoiceCost tap)
        {
            tap.ChooseTapped(objects?.Cast<Permanent>().ToList());
            return;
        }
        CardChoiceOf(ability, ability.Controller)?.Choose(objects);
    }

    internal static bool IsOpaque(IManaAbility ability) =>
        ability.HasAdditionalCost && (ability.ExtraCost is null or { Opaque: true })
        && !ability.CostSacrificesOnlyItsSource && BaseAbility(ability) is not ManaAbility { SacrificeChoiceCost: not null };

    public static bool MayRepeat(IManaAbility ability) =>
        !ability.TapsAsCost && !ability.CostSacrificesOnlyItsSource
        && !IsOpaque(ability)
        && BaseAbility(ability) is not ManaAbility { OnceEachTurnLine: not null };

    // One permanent may have several independent costs, even when each ability
    // can only be used once (e.g. tap for mana, then sacrifice the source).
    public static bool CanUseMoreThanOnce(IReadOnlyList<IManaAbility> abilities)
    {
        if (!abilities.Any(a => !a.TapsAsCost)) return false;
        if (abilities.Any(MayRepeat)) return true;
        var tapless = abilities.Where(a => !a.TapsAsCost).ToArray();
        if (abilities.Any(a => a.TapsAsCost && !a.CostSacrificesOnlyItsSource && !IsOpaque(a))) return true;
        var turnLimits = tapless.Where(a => !IsOpaque(a) && !a.CostSacrificesOnlyItsSource)
            .Select(a => (BaseAbility(a) as ManaAbility)?.OnceEachTurnLine).Distinct().Count();
        return turnLimits + (tapless.Any(a => a.CostSacrificesOnlyItsSource || IsOpaque(a)) ? 1 : 0) > 1;
    }

    internal static bool HasVariableOutput(IManaAbility ability) =>
        BaseAbility(ability) is ManaAbility { OutputRead.From: not ManaReadFrom.FixedChoice } or ManaAbility { PostCostOutput: not null };

    /// <summary>#5903 — whether the search in order can find a source making
    /// more than it shows now, so that what each shows is no upper bound. A
    /// graveyard read cannot: the search puts no card into a graveyard, it only
    /// leaves cards out (<see cref="ManaRead.Graveyard{T}"/>; Majik-Gaming/majik#5931
    /// is the payment this misses).</summary>
    internal static bool CanShowMoreLater(IManaAbility ability) => HasVariableOutput(ability)
        && BaseAbility(ability) is not ManaAbility { OutputRead.From: ManaReadFrom.Graveyard };

    public static bool NeedsTracking(IManaAbility ability) => ReasonFor(ability) != OrderedReason.None;

    internal static OrderedReason ReasonFor(IManaAbility ability)
    {
        if (BaseAbility(ability) is ManaAbility { ReadsPaymentState: true }) return OrderedReason.ReadsPaymentState;
        if (MayRepeat(ability)) return OrderedReason.Repeatable;
        if (IsOpaque(ability)) return OrderedReason.Opaque;
        if (ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource) return OrderedReason.SacrificeOrDiscard;
        var triggeredDamage = HasTriggeredDamage(ability);
        return ability.ExtraCost switch
        {
            // CR 605.3a. The resulting damage does not make a filter or counter cost order-free.
            { Mana: not null } when triggeredDamage => OrderedReason.ManaPrice,
            { PlacedCounter: not null } or { RemovedCounter: not null } when triggeredDamage => OrderedReason.Counter,
            not ({ Life: > 0 } or { Energy: > 0 } or { Component: not null } or { SacrificesWhenEmpty: true }) =>
                triggeredDamage ? OrderedReason.DamageToYou : OrderedReason.None,
            { Mana: not null } => OrderedReason.ManaPrice,
            { Component: not null } => OrderedReason.CostComponent,
            { SacrificesWhenEmpty: true } or { PlacedCounter: not null } or { RemovedCounter: not null } => OrderedReason.Counter,
            { DamageToController: > 0 } => OrderedReason.DamageToYou,
            { Life: > 0 } => OrderedReason.PaidLife,
            _ => OrderedReason.PaidEnergy,
        };
    }

    /// <summary>
    /// CR 601.2g — whether the order of this activation among the others does
    /// not matter: it taps its source once and costs only life, damage to you
    /// or energy. Such activations interact only through the life and energy
    /// totals, so a payment with them is a choice of sources under a budget,
    /// with the life paid before the damage is dealt (CR 119.4, 120.3).
    /// </summary>
    internal static bool HasTriggeredDamage(IManaAbility ability) =>
        ability is ProjectedManaAbility { Bundle.DamageSources.Count: > 0 };

    internal static bool IsOrderFree(IManaAbility ability) =>
        ReasonFor(ability) is OrderedReason.PaidLife or OrderedReason.DamageToYou or OrderedReason.PaidEnergy
        && ability.TapsAsCost && !ability.CostSacrificesOrDiscards
        && (ability.ExtraCost is { Opaque: false, OnlyTaps: false }
            || ability.ExtraCost is null && HasTriggeredDamage(ability));

    /// <summary>#5903 — whether this mana ability has a read the search cannot
    /// make: a condition or an output nobody declared (<see cref="ManaRead"/>),
    /// so it may not follow a paid resource (<see cref="Advance"/>).</summary>
    internal static bool HasOpaqueRead(IManaAbility ability) =>
        BaseAbility(ability) is ManaAbility { HasOpaqueCondition: true } or ManaAbility { HasOpaqueOutput: true };

    /// <summary>#5903, CR 601.2g — an opaque read whose ability only taps: it
    /// needs no earlier activation, so it can always be activated before
    /// anything is paid.</summary>
    internal static bool ReadsTheBoardFirst(IManaAbility ability) =>
        ability.TapsAsCost && Costs.ManaPaymentResolver.IsFree(ability) && HasOpaqueRead(ability);

    /// <summary>
    /// #5903 — a life payment that nothing has to come before: its only cost
    /// besides tapping is life (no mana price, counter, sacrifice or other
    /// part) and what it makes is declared (Spire of Industry, Channel, Mana
    /// Confluence). Any payment stays legal with it made before every damage
    /// (CR 119.4, 120.3): damage has no condition, and life payments only need
    /// the life total to cover their sum.
    /// </summary>
    internal static bool PaysLifeAhead(IManaAbility ability) =>
        ability.ExtraCost is
        {
            Life: > 0, DamageToController: 0, Energy: 0, Mana: null, Component: null,
            Opaque: false, PlacedCounter: null, RemovedCounter: null, SacrificesWhenEmpty: false,
        }
        && !ability.CostSacrificesOrDiscards && !HasVariableOutput(ability) && !HasOpaqueRead(ability);

    /// <summary>
    /// #5903 — this state after activations decided ahead of a search: they
    /// may be ordered after any opaque read the search activates, so no
    /// resource counts as paid before it. Only <paramref name="deferredDamage"/>
    /// is dealt after the search's <see cref="PaysLifeAhead"/> payments.
    /// </summary>
    internal ManaPaymentState DecidedAhead(int deferredDamage) =>
        this with { HasPaidResource = false, Owed = deferredDamage };

    public bool CanPayLife(int amount, bool keepLastLife) =>
        (amount == 0 || HasLife(amount, keepLastLife: false) && Rules.LifePayment.CanPay(Payer, amount))
        && (!keepLastLife || !UncertainDamage && Life - Damage - amount > 0);

    /// <summary>CR 704.5a — whether the life left covers losing
    /// <paramref name="total"/> more, paid or dealt as damage, and leaves some
    /// when <paramref name="keepLastLife"/>. Losing none is always possible.
    /// Damage is not a payment: it is dealt to a player who can't lose life
    /// too (CR 119.8), so this does not ask whether they can.</summary>
    internal bool HasLife(int total, bool keepLastLife) =>
        total == 0 || !UncertainDamage && (keepLastLife ? Life - Damage - total > 0 : Life - Damage >= total);

    public bool CanFinish(ManaSpendContext? spend, int reservedLife = 0, bool keepLastLife = false, Action? undecided = null)
    {
        if (spend?.ReusesFixedObject == true) return false;
        var life = reservedLife + (spend?.ReservedLife ?? 0);
        if (!CanPayLife(life, keepLastLife && life > 0))
        {
            if (life > 0 && UncertainDamage && Rules.LifePayment.CanPay(Payer, life)) undecided?.Invoke();
            return false;
        }
        return spend?.ObjectCosts is not { Count: > 0 } costs || ObjectPayment.CanFinish(Payer, costs,
            card => IsUnavailable(card) || Reserved(spend?.Taken, card),
            card => IsUnavailable(card) || Tapped.Contains(card) || Reserved(spend?.Tapped, card), spend.Value.ObjectNominations);
    }

    private bool KeepsIntrinsicMana(Permanent land, CardSubtype basic, Action? undecided)
    {
        var types = CharacteristicView(Sublayer.Type, needsBoardFacts: false, intrinsicLandManaOnly: true,
            intrinsicSubtype: basic, intrinsicSource: land);
        if (types is null) return true;
        const CharacteristicSet facts = CharacteristicSet.Controller | CharacteristicSet.Types | CharacteristicSet.Subtypes;
        if (!types.View.TryGet(land.Ref, out var row)) return false;
        if (!types.IsKnown(land.Ref, facts))
        {
            undecided?.Invoke();
            return false;
        }
        if (row.Controller != Payer.Ref || !row.Types.Contains(CardType.Land)) return false;
        if (row.Subtypes.Contains(basic)) return true;

        // #4479: the live and projected layers can disagree on an opening subtype.
        // Keep the live offer when the prefix could not change the early layers.
        return CounterChanges.IsEmpty && StableTypeEffects(Payer, Unavailable, counters: null);
    }

    /// <summary>CR 601.2g, 613. Whether the permanents this payment has left still have the <paramref name="reads"/>
    /// of the live board: nothing has happened but the tap of <paramref name="source"/>, or nothing that has happened
    /// can change them.</summary>
    internal bool KeepsLiveCharacteristics(ICard source, CharacteristicSet reads)
    {
        if (!ReservedByOpaqueCost.IsEmpty || UncertainDamage) return false;
        var changes = PaymentCharacteristicStability.TapChanges;
        if (Damage != 0 || Life != Payer.LifeTotal) changes |= PaymentReadInputs.Life;
        if (!CounterChanges.IsEmpty) changes |= PaymentReadInputs.Counters;
        return changes == PaymentCharacteristicStability.TapChanges && Unavailable.IsEmpty
                && Tapped.Count == 1 && Tapped.Contains(source)
            || PaymentCharacteristicStability.IsFixed(Payer, reads, changes, departures: Unavailable);
    }

    /// <summary>CR 602.2b, 605.3a. The payment after <paramref name="ability"/>, for each way to activate it.
    /// <paramref name="undecided"/> is called when this order is left out because the board can't be projected
    /// past it: finding no payment then proves nothing.</summary>
    public IEnumerable<(IManaAbility Step, ManaPaymentState After)> Advance(IManaAbility ability,
        ManaSpendContext? spend, IReadOnlyList<ManaUnit>? mana = null, IReadOnlyList<ICard>? objects = null,
        bool keepLastLife = false, int reservedLife = 0, Func<ICard, object>? equivalent = null, int demand = 1,
        IReadOnlyList<ICard>? objectPrefix = null, bool anySource = false, bool recomputeOutput = false,
        ManaPaymentResolver.OpeningReads? openingReads = null, Func<bool>? canContinue = null, Action? undecided = null)
    {
        if (ability.Source is not ICard source || IsUnavailable(source)) yield break; // Refused: source absent.
        var baseAbility = BaseAbility(ability);
        if (source is Permanent permanentSource
            && (permanentSource.IsPhasedOut || !ActivationZone.WorksFrom(baseAbility, source.Zone)))
            yield break; // Refused: source outside the ability's activation zone.
        if (ability.TapsAsCost && Tapped.Contains(source)) yield break; // Refused: already tapped.
        var price = ability.ExtraCost;
        var original = baseAbility as ManaAbility;
        var postCost = original?.PostCostOutput;
        if (original?.GivenBy is { } basic && source is Permanent land && openingReads?.StableLandTypes != true
            && !KeepsIntrinsicMana(land, basic, undecided)) yield break; // Judged by KeepsIntrinsicMana.
        if (postCost is not null)
        {
            var controlled = CharacteristicView(Sublayer.Control, needsBoardFacts: false);
            if (IsUnavailable(postCost.Source) || postCost.Source is { IsPresentOnBattlefield: false })
                yield break; // Refused: output source absent.
            if (!ReservedByOpaqueCost.IsEmpty || controlled?.IsKnown(postCost.Source.Ref, CharacteristicSet.Controller) == false)
            {
                undecided?.Invoke();
                yield break;
            }
            if (controlled is not null
                && (!controlled.View.TryGet(postCost.Source.Ref, out var bearer) || bearer.Controller != Payer.Ref))
                yield break; // Refused: output source outside payer control.
        }
        var turnLine = original?.OnceEachTurnLine;
        if (turnLine != null && UsedThisTurn.Contains((source, turnLine))) yield break; // Refused: once per turn.
        if (((HasPaidResource || HasUnprojectedMana) && original is { HasOpaqueCondition: true } or { HasOpaqueOutput: true })
            || (HasUnprojectedMana && (((original?.ConditionRead?.Inputs ?? PaymentReadInputs.None)
                | (original?.OutputRead?.Inputs ?? PaymentReadInputs.None)) & PaymentReadInputs.UnspentMana) != 0))
        {
            undecided?.Invoke();
            yield break;
        }
        if (original is { HasOpaqueCondition: true } && !original.OpaqueConditionHolds())
            yield break; // Refused: live condition false.
        if (original?.ConditionRead is { } condition && (openingReads?.Condition(ability) ?? condition.Decide(this)) is not true and var holds)
        {
            if (holds is null) undecided?.Invoke();
            yield break; // Refused: projected condition false, when it is known.
        }

        var life = price is { DamageToController: 0 } ? price.Life : 0;
        var energy = price?.Energy ?? 0;
        reservedLife += spend?.ReservedLife ?? 0;
        var damage = price?.DamageToController ?? 0;
        // #5903 — damage that is dealt later does not stand against this payment.
        var payer = Owed > 0 && PaysLifeAhead(ability) ? this with { DirectDamage = DirectDamage - Owed } : this;
        if (energy > Energy) yield break; // Refused: insufficient energy.
        if (!payer.CanPayLife(life + reservedLife, keepLastLife && life + damage + reservedLife > 0))
        {
            if (payer.UncertainDamage && Rules.LifePayment.CanPay(Payer, life + reservedLife)) undecided?.Invoke();
            yield break; // Refused: insufficient known life or payment permission.
        }
        // A trigger on the tap deals its damage after the payment: it counts only against a last life that is kept.
        var waiting = keepLastLife ? ManaAbilityCosts.TapDamage(ability) : 0;
        if (keepLastLife && damage + waiting > 0 && !HasLife(damage + waiting + life + reservedLife, keepLastLife: true))
        {
            if (UncertainDamage) undecided?.Invoke();
            yield break; // Refused: the known life would not last.
        }

        var next = this with
        {
            Life = Life - life,
            Energy = Energy - energy,
            DirectDamage = DirectDamage + damage + waiting,
            HasPaidResource = HasPaidResource || life + energy + damage > 0
                || price is { PlacedCounter: not null } or { RemovedCounter: not null }
                || ability.CostSacrificesOnlyItsSource || IsOpaque(ability),
            Tapped = ability.TapsAsCost ? Tapped.Add(source) : Tapped,
            UsedThisTurn = turnLine == null ? UsedThisTurn : UsedThisTurn.Add((source, turnLine)),
        };
        if (price?.RemovedCounter is { } kind && source is Permanent permanent)
        {
            var remaining = permanent.Counters.Count(kind) + CounterChanges.GetValueOrDefault((source, kind));
            if (remaining < 1) yield break; // Refused: no counter to remove.
            next = next.ChangeCounter(source, kind, -1);
            if (price.SacrificesWhenEmpty && remaining == 1)
            {
                if (!CanTake(source, spend)) yield break; // Refused: the cost reserves this object.
                next = next with { Unavailable = next.Unavailable.Add(source) };
            }
        }
        if (price?.PlacedCounter is { } placed) next = next.ChangeCounter(source, placed, 1);
        if (ability.CostSacrificesOnlyItsSource || IsOpaque(ability))
        {
            if (!CanTake(source, spend)) yield break; // Refused: the cost reserves this object.
            next = ability.CostSacrificesOnlyItsSource
                ? next with { Unavailable = next.Unavailable.Add(source) }
                : next with { ReservedByOpaqueCost = next.ReservedByOpaqueCost.Add(source) };
        }

        // CR 605.3a, 608.2h. This payment may end or begin the effect that makes a
        // source a Treasure: its units are marked as it will be.
        var rereads = TreasuresCanChange(Payer);
        IEnumerable<(IManaAbility Step, ManaPool After)> Activate(IManaAbility projected, ManaPaymentState paid)
        {
            projected = ProjectedManaAbility.WithoutTriggersOf(projected, paid.Unavailable);
            if ((rereads ? MarkedAs(projected, paid) : projected) is { } made)
                return Payment.ActivateFrom(Pool, made, mana, anySource, canContinue);
            undecided?.Invoke();
            return [];
        }

        var production = postCost is not null ? null
            : (HasPaidResource || recomputeOutput) && original?.OutputRead is { } output
            && openingReads?.FixedOutput(ability) != true
            ? ProjectedManaAbility.WithProduction(ability, output.In(this), spend, demand) : (IEnumerable<IManaAbility>)[ability];
        foreach (var (selected, tap) in next.Choices(
                     next.ChoiceAt(this, ability, spend, undecided, openingReads?.MaterialChoicesVary == false),
                     spend, objects, equivalent, objectPrefix, canContinue))
        {
            var paid = selected.Count == 0 ? next
                : tap ? next with { Tapped = next.Tapped.Union(selected) }
                : next with { Unavailable = next.Unavailable.Union(selected), HasPaidResource = true };
            var outcomes = production?.SelectMany(projected => Activate(projected, paid));
            if (postCost is not null)
            {
                if ((openingReads?.PostCostAmount(ability) ?? postCost.In(paid)) is { } amount)
                    outcomes = ProjectedManaAbility.WithProduction(ability, amount, spend, demand)
                        .SelectMany(projected => Activate(projected, paid));
                else
                {
                    // An unknown maximum has no proved positive lower bound.
                    if (postCost is not PostCostManaOutput alternate)
                    {
                        undecided?.Invoke();
                        continue;
                    }
                    // The live activation deposits its full output. A surplus
                    // must not change the characteristics used by a later cost.
                    if (Payer.Game?.Services.Effects.RegisteredEffects.Any(effect =>
                            ((effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint)?.ManaRead.ReadsPool == true) == true)
                    {
                        undecided?.Invoke();
                        continue;
                    }
                    outcomes = ProjectedManaAbility.WithGuaranteedProduction(ability, alternate.Base, alternate.Instead, spend, demand)
                        .SelectMany(projected => Activate(projected, paid));
                    paid = paid with { HasUnprojectedMana = true };
                }
            }
            foreach (var (step, pool) in outcomes!)
            {
                var after = paid with { Pool = pool };
                // CR 605.4a. The land's mana trigger resolves before the next activation's life cost.
                if (step is ProjectedManaAbility { Bundle.DamageSources: { Count: > 0 } damageSources })
                {
                    after = after.AfterTriggeredDamage(damageSources);
                    if (keepLastLife && after.UncertainDamage)
                    {
                        undecided?.Invoke();
                        continue;
                    }
                    if (keepLastLife && after.Life - after.Damage <= reservedLife)
                        continue; // Refused: known damage uses the reserved life.
                }
                yield return (selected.Count == 0 ? step : ProjectedManaAbility.WithCostObjects(step, selected), after);
            }
        }
    }

    /// <summary>CR 205.1, 613.1d — whether an effect in force can make a permanent a
    /// Treasure, or stop it being one, while a cost is paid. The usual type effects
    /// (Urborg, Blood Moon, an animated land) cannot, and then no board is projected.</summary>
    internal static bool TreasuresCanChange(Player payer)
    {
        if (payer.Game is not { } game) return false;
        var effects = game.Services.Effects.RegisteredEffects;
        for (var i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (effect.Layer > Layer.Type || !effect.ChangesCharacteristics || KeepsTreasures(effect)) continue;
            if (effect.StaticAbilityOf?.Zone is ZoneType.Hand or ZoneType.Library) continue;
            if (effect.StaticAbilityOf is { IsPresentOnBattlefield: true } || effect.IsLive()) return true;
        }
        return false;

        static bool KeepsTreasures(ContinuousEffect effect)
        {
            // CR 707.2. A copy that does not end during the payment stays what it is.
            if (effect is DefinedEffect { Copy: not null } copy)
                return ((IDefinedEffect)copy).Def.Duration is not DurationDef.Conditional;
            if (((effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint) is not { } definition) return false;
            foreach (var part in definition.Parts)
                if (part.Sublayer <= Sublayer.Type && part is not LayerPart.Control
                    && (part is not LayerPart.Type type || !type.Change.Preserves(CardSubtype.Treasure))) return false;
            return true;
        }
    }

    // CR 106.3, 608.2h. The ability with each unit's Treasure mark as its source is once
    // its activation's own cost is paid, or as it last was if that cost took it.
    // Null when that is not known: this order is refused.
    private IManaAbility? MarkedAs(IManaAbility ability, ManaPaymentState paid)
    {
        var units = ProjectedManaAbility.UnitsOf(ability);
        if (units.Count == 0 || paid.CharacteristicView(Sublayer.Type, needsBoardFacts: false) is not { } now) return ability;
        ManaCharacteristics? before = null;
        ManaUnit[]? marked = null;
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            var types = now;
            if (!types.View.TryGet(unit.Source, out var row))
            {
                types = before ??= CharacteristicView(Sublayer.Type, needsBoardFacts: false);
                if (types is null || !types.View.TryGet(unit.Source, out row)) continue;
            }
            if (!types.IsKnown(unit.Source, CharacteristicSet.Subtypes)) return null;
            var treasure = row.Subtypes.Contains(CardSubtype.Treasure);
            if (treasure == unit.Treasure) continue;
            marked ??= [.. units];
            marked[i] = unit with { Treasure = treasure };
        }
        return marked is null ? ability : ProjectedManaAbility.WithUnits(ability, marked);
    }

    /// <summary>The units <paramref name="ability"/> adds when activated after what this
    /// state has tapped and lost, and the state after it; null units when that order is
    /// refused (<see cref="Advance"/>).</summary>
    internal (IReadOnlyList<ManaUnit>? Units, ManaPaymentState After) Produce(IManaAbility ability)
    {
        var after = this;
        if (ability.Source is ICard source)
        {
            if (ability.TapsAsCost) after = after.WithTap(source);
            if (ability.CostSacrificesOnlyItsSource) after = after with { Unavailable = after.Unavailable.Add(source) };
        }
        if ((ability as ProjectedManaAbility)?.CostObjects is { Count: > 0 } objects)
            after = ability.ExtraCost?.Component is ITapChoiceCost
                ? after with { Tapped = after.Tapped.Union(objects) }
                : after with { Unavailable = after.Unavailable.Union(objects) };
        var marked = MarkedAs(ability, after);
        return (marked is null ? null : ProjectedManaAbility.UnitsOf(marked), after);
    }

    private ManaPaymentState AfterTriggeredDamage(IReadOnlyList<ManaTriggerDamage> sources)
    {
        var state = this;
        foreach (var (source, amount) in sources)
        {
            if (state.Unavailable.Contains(source)) continue;
            var hit = DamageFunnel.IntentFor(Payer, amount, source, combat: false)!;
            state = state.AfterHit(hit);
        }
        return state;
    }

    private ManaPaymentState AfterHit(DamageIntent hit)
    {
        const int maxPaths = 120;
        var distinct = new Dictionary<string, PaymentDamagePath>();
        var uncertain = UncertainDamage;
        foreach (var path in DamagePaths)
        {
            var outcomes = Payer.Replacements is { } bus
                ? bus.PreviewPaymentDamage(hit, ViewFor(path), path)
                : [path with { LifeLost = path.LifeLost + (ReplacementBus.PaymentLifeLost(hit, Payer) ?? 0) }];
            foreach (var outcome in outcomes)
            {
                if (outcome is null)
                {
                    uncertain = true;
                    continue;
                }
                distinct.TryAdd(outcome.Key, outcome);
                if (distinct.Count > maxPaths)
                    return this with { UncertainDamage = true, HasPaidResource = true };
            }
        }
        return this with
        {
            DamagePaths = [..distinct.Values.OrderBy(path => path.Key, StringComparer.Ordinal)],
            RiderDamage = distinct.Count == 0 ? RiderDamage : distinct.Values.Max(path => path.LifeLost),
            UncertainDamage = uncertain,
            HasPaidResource = true,
        };
    }

    private PaymentDamageView ViewFor(PaymentDamagePath path)
    {
        var prefix = this with { RiderDamage = path.LifeLost };
        return new(Payer, prefix.Life - prefix.Damage,
            new Lazy<ManaCharacteristics?>(() => prefix.CharacteristicView(Sublayer.Type, needsBoardFacts: true)),
            Unavailable, !ReservedByOpaqueCost.IsEmpty);
    }

    private ManaPaymentState ChangeCounter(ICard source, CounterType type, int delta)
    {
        var key = (source, type);
        var change = CounterChanges.GetValueOrDefault(key) + delta;
        return this with { CounterChanges = change == 0 ? CounterChanges.Remove(key) : CounterChanges.SetItem(key, change) };
    }

    private ObjectPayment.Part? ChoiceAt(ManaPaymentState before, IManaAbility ability, ManaSpendContext? spend,
        Action? undecided, bool fixedMaterial)
    {
        var component = ChoiceCostOf(ability);
        BindChoice(component, ability, Payer);
        var projected = fixedMaterial || !ObjectPayment.IsMaterial(component) || ability.Source is not Permanent source
            ? null : ProjectMaterial(before, source, component!, spend, undecided);
        return ObjectPayment.Describe(component, Payer, projected);
    }

    private IEnumerable<(IReadOnlyList<ICard> Selected, bool Tap)> Choices(ObjectPayment.Part? choice,
        ManaSpendContext? spend, IReadOnlyList<ICard>? named, Func<ICard, object>? equivalent, IReadOnlyList<ICard>? prefix,
        Func<bool>? canContinue)
    {
        if (choice is not null)
        {
            bool tap = choice.Cost is ITapChoiceCost;
            var eligible = choice.Eligible.Where(card => CanChoose(card, spend, tap)).ToArray();
            prefix ??= [];
            if (prefix.Distinct().Count() != prefix.Count || !prefix.All(eligible.Contains)) yield break;
            if (named is not null)
            {
                if (choice.Allows(Payer, named) && named.Distinct().Count() == named.Count && named.All(eligible.Contains))
                    yield return (named, tap);
                yield break;
            }

            var selection = choice.GroupSelection;
            var groups = selection is { HasGroupConditions: true }
                ? selection.Groups(Payer, eligible.Cast<Card>().ToArray(), prefix.Cast<Card>().ToArray(), canContinue)
                : Select(eligible.Where(card => !prefix.Contains(card)), choice.Count - prefix.Count, null, equivalent, canContinue)
                    .Select(rest => (IReadOnlyList<ICard>)[.. prefix, .. rest]);
            foreach (var group in groups) yield return (group, tap);
        }
        else if (named is null or { Count: 0 }) yield return ([], false);
    }

    // CR 601.2g, 605.3a, 613, 701.21a. Read eligibility between activations.
    // The current activation's reserved objects are excluded, but its costs
    // have not changed the characteristics used to choose those objects.
    private IReadOnlyList<ICard>? ProjectMaterial(ManaPaymentState before, Permanent source, object cost,
        ManaSpendContext? spend, Action? undecided)
    {
        var filter = ObjectPayment.MaterialFilter(cost);
        var tap = cost is ITapChoiceCost;
        var through = ManaRead.Through(filter?.Reads ?? CharacteristicSet.All);
        if (before.ReservedByOpaqueCost.IsEmpty && !ObjectPayment.HasMaterialEffects(Payer, through, !tap)
            && (filter is null || ManaRead.InputsOf(filter) == PaymentReadInputs.None)) return null;
        var projection = before.MaterialView(through);
        if (projection is null && before.ReservedByOpaqueCost.IsEmpty) return null;
        if (projection is null || filter is null || !before.ReservedByOpaqueCost.IsEmpty
            || before.HasUnprojectedMana && (ManaRead.InputsOf(filter) & PaymentReadInputs.UnspentMana) != 0
            || !tap && Payer.Game!.Services.Effects.HasSacrificeRestrictions)
        {
            undecided?.Invoke();
            return [];
        }

        var view = projection.View;
        var scope = new EffectScope(view, source.Ref, Payer.Ref);
        if (!projection.IsKnown(source.Ref, CharacteristicSet.Controller))
        {
            undecided?.Invoke();
            return [];
        }
        if (!view.TryGet(source.Ref, out var bearer) || bearer.Controller != scope.You) return [];

        var eligible = new List<Permanent>();
        foreach (var player in Payer.Game!.Players)
        foreach (var card in player.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent { IsPresentOnBattlefield: true } candidate
                || !CanChoose(card, spend, tap) || tap && candidate.IsTapped
                || view.Board.IndexOf(candidate.Ref) is not (>= 0 and var row)) continue;
            if (projection.IsKnown(row, CharacteristicSet.Controller) && view.Row(row).Controller != scope.You) continue;
            var matches = projection.Matches(filter, scope, row);
            if (matches == false) continue;
            if (matches is null || !projection.IsKnown(row, CharacteristicSet.Controller)) undecided?.Invoke();
            else eligible.Add(candidate);
        }
        return tap ? eligible : SacrificeTradePolicy.LeastValuableFirst(eligible, source);
    }

    private bool CanChoose(ICard card, ManaSpendContext? spend, bool tap) => tap
        ? !IsUnavailable(card) && !Tapped.Contains(card) && !Reserved(spend?.Tapped, card) && !Reserved(spend?.Attacking, card)
        : CanTake(card, spend);

    private bool CanTake(ICard card, ManaSpendContext? spend) =>
        !IsUnavailable(card) && !Reserved(spend?.Tapped, card) && !Reserved(spend?.Taken, card);

    private static bool Reserved(IReadOnlyCollection<ICard>? cards, ICard card) =>
        cards?.Contains(card, ReferenceEqualityComparer.Instance) == true;

    internal static IEnumerable<IReadOnlyList<ICard>> Select(IEnumerable<ICard> cards, int count,
        IReadOnlyList<ICard>? named, Func<ICard, object>? equivalent, Func<bool>? canContinue = null)
    {
        var eligible = cards.ToArray();
        if (count < 0 || count > eligible.Length) yield break;
        if (named != null)
        {
            if (named.Count == count && named.Distinct(ReferenceEqualityComparer.Instance).Count() == count
                && named.All(eligible.Contains))
                yield return named;
            yield break;
        }
        var chosen = new ICard[count];
        int[]? previous = null;
        bool[]? picked = null;
        if (equivalent is not null && count > 1)
        {
            previous = new int[eligible.Length];
            picked = new bool[eligible.Length];
            var last = new Dictionary<object, int>();
            for (var i = 0; i < eligible.Length; i++)
            {
                if (canContinue?.Invoke() == false) yield break;
                var key = equivalent(eligible[i]);
                previous[i] = last.GetValueOrDefault(key, -1);
                last[key] = i;
            }
        }
        foreach (var group in Pick(0, 0)) yield return group;

        IEnumerable<IReadOnlyList<ICard>> Pick(int depth, int start)
        {
            if (canContinue?.Invoke() == false) yield break;
            if (depth == count)
            {
                yield return (ICard[])chosen.Clone();
                yield break;
            }
            var seen = equivalent is not null && previous is null ? new HashSet<object>() : null;
            for (var i = start; i <= eligible.Length - (count - depth); i++)
            {
                if (canContinue?.Invoke() == false) yield break;
                if (seen != null && !seen.Add(equivalent!(eligible[i]))) continue;
                // For a count of this class, take its first eligible
                // members. Skipping one and taking a later one would visit
                // the same counts again with a less preferred combination.
                if (previous is not null && previous[i] is var earlier and >= 0 && !picked![earlier]) continue;
                chosen[depth] = eligible[i];
                if (picked is not null) picked[i] = true;
                foreach (var group in Pick(depth + 1, i + 1)) yield return group;
                if (picked is not null) picked[i] = false;
            }
        }
    }
}
