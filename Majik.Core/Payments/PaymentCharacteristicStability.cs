using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Payments;

/// <summary>CR 601.2g, 605.3a, 613. Prove that a read can use the opening
/// characteristics despite the specified changes during mana payment.</summary>
internal static class PaymentCharacteristicStability
{
    internal const CharacteristicSet PowerAndToughness = CharacteristicSet.Power | CharacteristicSet.Toughness;
    internal const CharacteristicSet EarlyCharacteristics = CharacteristicSet.Controller | CharacteristicSet.Types
        | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes | CharacteristicSet.Name | CharacteristicSet.ManaCost;
    internal const PaymentReadInputs TapChanges = PaymentReadInputs.Tapped | PaymentReadInputs.UnspentMana;

    internal static bool IsFixed(Player payer, CharacteristicSet reads, PaymentReadInputs changes,
        bool exactAbilities = false, bool haste = false, IReadOnlySet<ICard>? departures = null,
        bool payerPowerOnly = false, ViewSelector? selection = null, Permanent? reader = null,
        CharacteristicSet counterWrites = PowerAndToughness | CharacteristicSet.Abilities, bool manaTriggers = false,
        bool localManaGrantsMayChange = false, bool survivingRowsOnly = false, HashSet<ICard>? changing = null)
    {
        if (payer.Game is not { } game) return true;
        var hasDepartures = departures is { Count: > 0 };
        var effects = game.Services.Effects.RegisteredEffects
            .Where(effect => CouldApply(effect, departures))
            .Select(effect => (Effect: effect, Definition: (effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint))
            .ToArray();
        Dictionary<ICard, CharacteristicSet>? writesByDeparture = null;
        Dictionary<ICard, CharacteristicSet>? unfilteredWritesByCard = null;
        var writers = new List<Writer>();
        ContinuousEffect? current = null;
        var hasCopy = false;
        foreach (var (effect, definition) in effects)
        {
            if (definition is null) return false;
            var anchor = (effect as IDefinedEffect)?.Anchor ?? effect.Source;
            var source = (effect as StaticAbilityEffect)?.StaticSource ?? anchor;
            var legacyRead = effect.PaymentRead;
            var opaque = HasOpaqueInputs(effect);
            // A resolved change can end when its single recipient leaves
            // without changing what any surviving candidate is (CR 611.2a).
            var fixedOnRecipient = survivingRowsOnly && effect is DefinedEffect { Grant: null, RequiredAbility: null }
                && definition.Affects == Selector.Source && definition.Duration is not DurationDef.Conditional
                && legacyRead is null && effect.TrackedCards.All(card => ReferenceEquals(card, anchor));
            var leaves = !fixedOnRecipient && (Departs(source) || Departs(effect.PaymentRecipient)
                || effect.RequiredAbility is { } required && Departs(required.Card)
                || hasDepartures && effect.TrackedCards.Any(Departs));
            var you = hasDepartures ? EffectController(effect, anchor) : null;
            current = effect;
            AddDefinition(definition, anchor, you, opaque || leaves || LegacyReadVaries(legacyRead, anchor, you),
                legacyRead?.Reads ?? CharacteristicSet.None, (effect as DefinedEffect)?.Condition, fixedOnRecipient);
        }

        current = null;
        // Legacy callbacks have a known write even when their inputs are opaque.
        // A creature's typed characteristic-defining count is the same read as a layer 7a formula.
        if ((changes & PaymentReadInputs.Counters) != 0 && counterWrites != CharacteristicSet.None)
            writers.Add(new(counterWrites, CharacteristicSet.None, Varies: true,
                ChangesHaste: (counterWrites & CharacteristicSet.Abilities) != 0));
        // A legacy P/T modifier writes only on its bearer. Even an opposing
        // bearer's power matters if another effect can read it (CR 613.8).
        var otherPowerModifier = false;
        foreach (var card in game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>())
        {
            if (card.PowerToughnessModifier is { } modifier)
            {
                if (payerPowerOnly && HasOtherController(card, payer, UnfilteredWritesOn(card)))
                    otherPowerModifier = true;
                else
                    AddLegacyPower(modifier.PaymentRead, card);
            }
            if (card.CharacteristicPowerToughness is not { } cda) continue;
            if (cda.SourceIndependentCount is { } count)
                writers.Add(new(PowerAndToughness, count.Reads,
                    QuantityVaries(count, card, hasDepartures ? FixedController(card) : null)));
            else if (cda.Formula is { } formula)
            {
                var you = hasDepartures ? FixedController(card) : null;
                writers.Add(new(PowerAndToughness, formula.Reads | CharacteristicSet.Controller,
                    QuantityVaries(formula.Power, card, you) || QuantityVaries(formula.Toughness, card, you)));
            }
            else AddLegacyPower(cda.PaymentRead, card);
        }
        if (otherPowerModifier && (hasCopy || writers.Any(writer => (writer.Reads & PowerAndToughness) != 0)))
            writers.Add(new(PowerAndToughness, CharacteristicSet.None, Varies: true));

        // Follow selector and formula reads transitively. Keep this independent
        // of layer order: allowing an extra edge only keeps the ordered search.
        var varying = CharacteristicSet.None;
        CharacteristicSet before;
        do
        {
            before = varying;
            foreach (var writer in writers)
            {
                if (!writer.Varies && (writer.Reads & varying) == 0) continue;
                if (ChangesARead(writer))
                {
                    if (changing is null) return false;
                    if (writer.ChangesManaRestriction) return false;
                }
                varying |= writer.Writes;
                // These writes can change whether any static ability, including
                // one with a P/T callback, exists on a source (CR 613.6).
                if (writer.ChangesStaticAbilities) varying = CharacteristicSet.All;
            }
        } while (before != varying);
        if (changing is not null)
        {
            // CR 611.3a, 613.6. Name the objects that a varying write can reach. Every other
            // object keeps its opening characteristics through the whole payment.
            var active = writers.Where(writer => ChangesARead(writer)
                && (writer.Varies || (writer.Reads & varying) != 0)).ToArray();
            if (active.Length != 0)
                foreach (var card in game.Players.SelectMany(player => player.Zones.Battlefield.CardsView))
                    if (!changing.Contains(card) && active.Any(writer => writer.Effect is not { } effect
                            || writer.Granted || Reaches(effect, card, useFilters: true)))
                        changing.Add(card);
            return true;
        }
        return (reads & varying) == 0 && (selection is null || !SelectorVaries(selection, reader, payer));

        bool ChangesARead(Writer writer) => (writer.Writes & reads) != 0 || exactAbilities && writer.ChangesExactAbilities
            || haste && writer.ChangesHaste || manaTriggers && writer.ChangesManaTriggers || writer.ChangesManaRestriction;

        bool Departs(ICard? card) => card is not null && departures?.Contains(card) == true;

        Player? FixedController(ICard card) => (UnfilteredWritesOn(card) & CharacteristicSet.Controller) == 0
            ? card.Controller ?? card.Owner
            : null;

        Player? EffectController(ContinuousEffect effect, Permanent? anchor) => effect switch
        {
            DefinedStaticEffect { StaticSourceZone: ZoneType.Graveyard } => anchor?.Owner,
            DefinedStaticEffect when anchor is not null => FixedController(anchor),
            DefinedEffect data => data.NamedPlayer ?? (anchor is null ? null : FixedController(anchor)),
            _ => null,
        };

        void AddLegacyPower(PaymentCharacteristicRead? read, Permanent card) =>
            writers.Add(new(PowerAndToughness, read?.Reads ?? CharacteristicSet.None,
                read is null || LegacyReadVaries(read, card, hasDepartures ? FixedController(card) : null)));

        bool LegacyReadVaries(PaymentCharacteristicRead? read, Permanent? anchor, Player? you) => read is not null
            && ((read.Inputs & changes) != 0 || read.Objects is { } objects && SelectorVaries(objects, anchor, you));

        void AddDefinition(ContinuousEffectDef definition, Permanent? anchor, Player? you, bool varies,
            CharacteristicSet legacyReads = CharacteristicSet.None, BoundDuration? bound = null, bool fixedOnRecipient = false,
            bool granted = false)
        {
            var selectionReads = (definition.Affects is ViewSelector view ? view.Reads : CharacteristicSet.All)
                | CharacteristicSet.Controller | legacyReads;
            // CR 611.3a. A departing member of a group whose abilities are added or removed
            // changes only its own application of the effect. A group read still asks its own selector.
            varies |= !fixedOnRecipient && (definition.Affects is ZoneSelector { Zone: ZoneType.Battlefield } members
                && (OnlyGivesActivated(definition) || definition.Parts.All(part => part is LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities }))
                ? FilterVaries(members.Filter, you) : SelectorVaries(definition.Affects, anchor, you));
            if (definition.Duration is DurationDef.Conditional conditional)
            {
                varies |= hasDepartures && (bound?.DependsOnDepartureOf(departures!) ?? true);
                foreach (var term in conditional.Conditions)
                {
                    varies |= term.State switch
                    {
                        DurationState.Tapped => changes.HasFlag(PaymentReadInputs.Tapped),
                        DurationState.HasCounter => changes.HasFlag(PaymentReadInputs.Counters),
                        _ => false,
                    };
                    selectionReads |= term.State switch
                    {
                        DurationState.ControlledByYou or DurationState.ControlledByNamedPlayer => CharacteristicSet.Controller,
                        DurationState.PowerAtMostOther => PowerAndToughness,
                        DurationState.Enchanted => CharacteristicSet.Types,
                        _ => CharacteristicSet.None,
                    };
                }
            }

            foreach (var part in definition.Parts)
            {
                hasCopy |= part is LayerPart.Copy;
                var writes = SeenChanges(part);
                var (exact, writesHaste, triggers, staticAbilities) = AbilityWrites(part);
                if (localManaGrantsMayChange && definition.Affects is ZoneSelector { Zone: ZoneType.Battlefield } grant
                    && IsLocalManaGrant(grant.Filter, part))
                    exact = triggers = false;
                var restrictsMana = part is LayerPart.Rule { Change: RuleChange.CantActivate { ExcludesManaAbilities: false } };
                if (writes == CharacteristicSet.None && !restrictsMana) continue;
                var formula = ManaCharacteristics.FormulaOf(part);
                var inputs = selectionReads | part.Reads;
                if (part is LayerPart.PtSwitch) inputs |= PowerAndToughness;
                writers.Add(new(writes, inputs,
                    varies || part is LayerPart.Opaque or LayerPart.Text
                        || QuantityVaries(formula?.Power, anchor, you) || QuantityVaries(formula?.Toughness, anchor, you),
                    exact, writesHaste, triggers, staticAbilities, restrictsMana, current, granted));

                foreach (var ability in StaticAbilitiesOf(part))
                    AddDefinition(ability.Effect, null, null, varies || hasDepartures, granted: true);
            }
        }

        bool SelectorVaries(Selector selector, Permanent? anchor, Player? you) => selector switch
        {
            SourceSelector source => Departs(anchor) || FilterVaries(source.Filter, you),
            AttachedToSelector attached => Departs(anchor?.AttachedTo) || FilterVaries(attached.Filter, you),
            ZoneSelector zone => FilterVaries(zone.Filter, you) || hasDepartures
                && (zone.Zone == ZoneType.Battlefield ? DepartureCanMatch(zone.Filter, you)
                    // CR 111.7. A departing token cannot add a card to
                    // a graveyard count, even if it has the counted type.
                    : !CountsGraveyardCards(zone) || departures!.Any(card => card is not Permanent { IsToken: true })),
            _ => true,
        };

        bool FilterVaries(ObjectFilter filter, Player? you) =>
            !filter.CanProjectMana || (ManaRead.InputsOf(filter) & changes) != 0
            || hasDepartures && ReadsDepartingObjects(filter, you);

        bool ReadsDepartingObjects(ObjectFilter filter, Player? you) => filter switch
        {
            ObjectFilter.And(var first, var second) => ReadsDepartingObjects(first, you) || ReadsDepartingObjects(second, you),
            ObjectFilter.Or(var first, var second) => ReadsDepartingObjects(first, you) || ReadsDepartingObjects(second, you),
            ObjectFilter.Not(var inner) => ReadsDepartingObjects(inner, you),
            ObjectFilter.ReadAs(var who, var inner) => ReadsDepartingObjects(inner, game.Players.FirstOrDefault(player => player.Ref == who)),
            ObjectFilter.ReadAsController(var inner) => ReadsDepartingObjects(inner, null),
            ObjectFilter.SourceMatches(var inner) => ReadsDepartingObjects(inner, you),
            ObjectFilter.YouControlOne(var inner) => DepartureCanMatch(inner, you, onlyYours: true) || ReadsDepartingObjects(inner, you),
            ObjectFilter.YouControlSeveral(_, var inner) => DepartureCanMatch(inner, you, onlyYours: true) || ReadsDepartingObjects(inner, you),
            ObjectFilter.AnyOnTheBattlefield(var inner) => DepartureCanMatch(inner, you) || ReadsDepartingObjects(inner, you),
            ObjectFilter.YouControlTotalPowerAtLeast => DepartureCanMatch(ObjectFilter.Is(CardType.Creature), you, onlyYours: true),
            ObjectFilter.DevotionBelow devotion => departures!.Any(card => ContributesDevotion(card, you, devotion)),
            // CR 601.2h. A departing card can add itself to the graveyard the filter counts.
            ObjectFilter.GraveyardQuantity count => SelectorVaries(count.Condition.Cards, null, you),
            ObjectFilter.WithAttached or ObjectFilter.AttachedToMatching or ObjectFilter.IsModified or ObjectFilter.IsTheAttachedHost
                or ObjectFilter.SourceIsAttached or ObjectFilter.SharesTypeWithHost => true,
            _ => false,
        };

        bool ContributesDevotion(ICard card, Player? you, ObjectFilter.DevotionBelow devotion)
        {
            var writes = UnfilteredWritesOn(card);
            if (HasOtherController(card, you, writes)) return false;
            // CR 700.5. A departing permanent contributes only symbols of
            // the specified colors, unless a copy or other writer can give it those symbols.
            return (writes & CharacteristicSet.ManaCost) != 0 || card is not Permanent permanent
                || Game.Devotion.Symbols(ManaCost.Parse(permanent.GetEffectiveManaCost()), devotion.Colors.AsSpan()) != 0;
        }

        bool DepartureCanMatch(ObjectFilter filter, Player? you, bool onlyYours = false) => departures!.Any(card =>
        {
            var writes = PossibleWritesOn(card);
            return !(onlyYours && HasOtherController(card, you, writes)) && CouldMatch(filter, card, you, writes);
        });

        bool CouldMatch(ObjectFilter filter, ICard card, Player? you, CharacteristicSet writes) => filter switch
        {
            ObjectFilter.And(var first, var second) => CouldMatch(first, card, you, writes) && CouldMatch(second, card, you, writes),
            ObjectFilter.Or(var first, var second) => CouldMatch(first, card, you, writes) || CouldMatch(second, card, you, writes),
            // An opening characteristic can exclude a candidate only if no
            // layer can write it, including at an intermediate layer (CR 613.6).
            ObjectFilter.ControlledByYou => !HasOtherController(card, you, writes),
            ObjectFilter.PermanentManaValue value when (writes & value.Reads) == 0 && card is Permanent permanent =>
                value.Includes(permanent.GetEffectiveManaValue()),
            ObjectFilter.HasCardType type when (writes & type.Reads) == 0 =>
                CurrentCharacteristics.HasType(card, type.Type),
            ObjectFilter.HasCardSubtype subtype when (writes
                & (subtype.Reads | CharacteristicSet.Types | CharacteristicSet.Abilities)) == 0 =>
                CurrentCharacteristics.HasSubtype(card, subtype.Subtype),
            _ => true,
        };

        CharacteristicSet PossibleWritesOn(ICard card)
        {
            if (writesByDeparture?.TryGetValue(card, out var prior) == true) return prior;
            var fields = WritesOn(card, useFilters: true);
            (writesByDeparture ??= new(ReferenceEqualityComparer.Instance)).Add(card, fields);
            return fields;
        }

        CharacteristicSet UnfilteredWritesOn(ICard card)
        {
            if (unfilteredWritesByCard?.TryGetValue(card, out var prior) == true) return prior;
            var fields = WritesOn(card, useFilters: false);
            (unfilteredWritesByCard ??= new(ReferenceEqualityComparer.Instance)).Add(card, fields);
            return fields;
        }

        CharacteristicSet WritesOn(ICard card, bool useFilters)
        {
            var writes = CharacteristicSet.None;
            foreach (var (effect, definition) in effects)
            {
                if (definition is null) return CharacteristicSet.All;
                var affectsCard = Reaches(effect, card, useFilters);
                // A granted static ability may write on a different object (CR 611.3a).
                foreach (var part in definition.Parts)
                    writes |= (affectsCard ? WritesToBearer(part) : CharacteristicSet.None) | GrantedWrites(part);
            }
            return writes;
        }

        bool Reaches(ContinuousEffect effect, ICard card, bool useFilters) =>
            effect is not IDefinedEffect data || data.Def.Affects switch
            {
                SourceSelector when data.Anchor is { } source => ReferenceEquals(source, card),
                AttachedToSelector when effect is DefinedStaticEffect { Anchor.AttachedTo: { } host } =>
                    ReferenceEquals(host, card),
                // Prove filter exclusions against the wider set of writes.
                // Writers cannot exclude each other by assuming each other absent.
                ZoneSelector { Zone: ZoneType.Battlefield } zone when useFilters
                    && (effect is DefinedStaticEffect || data.Anchor is null) =>
                    CouldMatch(zone.Filter, card, EffectController(effect, data.Anchor), UnfilteredWritesOn(card)),
                _ => true,
            };

        bool QuantityVaries(Quantity? quantity, Permanent? anchor, Player? you) => quantity switch
        {
            null or Quantity.Constant => false,
            Quantity.CountOf count => SelectorVaries(count.Selector, anchor, you),
            Quantity.CardTypesOf types => SelectorVaries(types.Selector, anchor, you),
            Quantity.DistinctOf distinct => SelectorVaries(distinct.Selector, anchor, you),
            Quantity.GreatestPowerOf greatest => SelectorVaries(greatest.Selector, anchor, you),
            Quantity.GreatestManaValueOf greatest => SelectorVaries(greatest.Selector, anchor, you),
            Quantity.TotalManaValueOf total => SelectorVaries(total.Selector, anchor, you),
            Quantity.AtLeastZero(var inner) => QuantityVaries(inner, anchor, you),
            Quantity.Negated(var operand) => QuantityVaries(operand, anchor, you),
            Quantity.Product(var each, _) => QuantityVaries(each, anchor, you),
            Quantity.BasicLandTypesOf types => SelectorVaries(types.Selector, anchor, you),
            Quantity.Sum(var left, var right) => QuantityVaries(left, anchor, you) || QuantityVaries(right, anchor, you),
            Quantity.UnspentMana => changes.HasFlag(PaymentReadInputs.UnspentMana),
            Quantity.LifeOfYou => changes.HasFlag(PaymentReadInputs.Life),
            Quantity.SourceCounterCount or Quantity.BandedByCounters => changes.HasFlag(PaymentReadInputs.Counters),
            Quantity.GreatestCommanderManaValueOfYou => hasDepartures && departures!.Any(game.Commanders.IsCommander),
            _ => true,
        };
    }

    private static bool HasOtherController(ICard card, Player? you, CharacteristicSet writes) =>
        you is not null && (writes & CharacteristicSet.Controller) == 0
        && (card.Controller ?? card.Owner) is { } controller && controller.Ref != you.Ref;

    private static bool CountsGraveyardCards(ZoneSelector zone) => zone.Zone == ZoneType.Graveyard
        && (zone.Filter is ObjectFilter.Not(ObjectFilter.IsAToken)
            || zone.Filter is ObjectFilter.And { A: ObjectFilter.OwnedByTheController, B: var named }
                && ZoneSelector.IsCardNoun(named)
            || zone.Filter is ObjectFilter.And { B: ObjectFilter.OwnedByTheController, A: var noun }
                && ZoneSelector.IsCardNoun(noun));

    internal static CharacteristicSet CounterWrites(CounterType? counter)
    {
        if (counter is null) return CharacteristicSet.None;
        if (CounterRules.Keyword(counter) is not null) return CharacteristicSet.Abilities;
        if (!CounterRules.TryPowerToughness(counter, out var power, out var toughness)) return CharacteristicSet.None;
        return (power == 0 ? CharacteristicSet.None : CharacteristicSet.Power)
            | (toughness == 0 ? CharacteristicSet.None : CharacteristicSet.Toughness);
    }

    /// <summary>Whether some of what <paramref name="effect"/> reads is known only to its own code.</summary>
    internal static bool HasOpaqueInputs(ContinuousEffect effect)
    {
        var grant = DefinedEffects.GrantOf(effect);
        return effect.PaymentRead is null && (effect is not IDefinedEffect && effect.PaymentDefinition is null
                || effect is DefinedStaticEffect { SelfGrant: not null, HasOpaqueGrantCondition: true })
            || grant is { HasOpaquePaymentInputs: true } && (effect.PaymentRead is null
                || grant is { ZoneMembershipInputs: false } && (grant.BuiltFrom is not null || grant.Candidates is not null));
    }

    internal static bool CouldApply(ContinuousEffect effect, IReadOnlySet<ICard>? departures)
    {
        if (!effect.ChangesCharacteristics && effect is not IDefinedEffect) return false;
        return effect is StaticAbilityEffect { StaticSource: { } source } stat
            ? source.Zone == stat.StaticSourceZone || departures?.Contains(source) == true
            : !effect.HasEnded();
    }

    internal static IEnumerable<AbilityDef.Static> StaticAbilitiesOf(LayerPart part) => part switch
    {
        LayerPart.Abilities { Change: AbilityChange.AddAbilities add } => add.Added.OfType<AbilityDef.Static>(),
        LayerPart.Copy copy => copy.Spec.Values.Abilities.Select(ability => ability.Def).OfType<AbilityDef.Static>(),
        _ => [],
    };

    // These grants can disappear with a named granter, without changing any
    // other ability or reading the identity of a different bearer (CR 611.3a).
    private static bool IsLocalManaGrant(ObjectFilter filter, LayerPart part) =>
        IsLocalToBearer(filter) && part is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
        && add.Added.All(ability => ability is Definitions.TapManaDef);

    private static bool IsLocalToBearer(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.ControlledByYou or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype => true,
        ObjectFilter.And(var first, var second) => IsLocalToBearer(first) && IsLocalToBearer(second),
        ObjectFilter.Or(var first, var second) => IsLocalToBearer(first) && IsLocalToBearer(second),
        ObjectFilter.Not(var inner) => IsLocalToBearer(inner),
        _ => false,
    };

    private static bool OnlyGivesActivated(ContinuousEffectDef definition) => definition.Parts.All(OnlyGivesActivated);

    private static bool OnlyGivesActivated(LayerPart part) =>
        part is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
        && add.Added.All(ability => ability is AbilityDef.Activated or Definitions.TapManaDef);

    // The fields a candidate's exclusion must assume can change. An ability write
    // is one of them because an ability such as changeling gives subtypes; an
    // activated or mana ability gives none.
    private static CharacteristicSet WritesToBearer(LayerPart part) =>
        OnlyGivesActivated(part) ? part.Changes & ~CharacteristicSet.Abilities : SeenChanges(part);

    // CR 611.3a, 613.1f. A grant that no payment can see anything of changes none, under whatever condition
    // (AbilityDef.PaymentSight).
    private static CharacteristicSet SeenChanges(LayerPart part) =>
        part is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
        && PaymentSights.Of(add.Added) == PaymentSight.Nothing ? CharacteristicSet.None : part.Changes;

    private static CharacteristicSet GrantedWrites(LayerPart part) => StaticAbilitiesOf(part)
        .SelectMany(ability => ability.Effect.Parts)
        .Aggregate(CharacteristicSet.None, (fields, child) => fields | child.Changes | GrantedWrites(child));

    private static (bool Exact, bool Haste, bool ManaTriggers, bool StaticAbilities) AbilityWrites(LayerPart part) => part switch
    {
        LayerPart.Abilities { Change: AbilityChange.AddAbilities add } => AbilityWrites(PaymentSights.Of(add.Added)),
        LayerPart.Abilities { Change: AbilityChange.RemoveKeywordAbility remove } => (false, IsHaste(remove.Keyword), false, false),
        _ => (part.Changes & CharacteristicSet.Abilities) != 0 ? (true, true, true, true) : default,
    };

    // Which abilities an object has: what a keyword and haste give is asked separately.
    private static (bool Exact, bool Haste, bool ManaTriggers, bool StaticAbilities) AbilityWrites(PaymentSight sight) =>
        ((sight & ~(PaymentSight.Keyword | PaymentSight.Haste)) != PaymentSight.Nothing,
            (sight & PaymentSight.Haste) != 0, (sight & PaymentSight.ManaTrigger) != 0, (sight & PaymentSight.Static) != 0);

    private static bool IsHaste(string keyword) => string.Equals(keyword, "Haste", StringComparison.OrdinalIgnoreCase);

    private readonly record struct Writer(CharacteristicSet Writes, CharacteristicSet Reads, bool Varies,
        bool ChangesExactAbilities = false, bool ChangesHaste = false, bool ChangesManaTriggers = false,
        bool ChangesStaticAbilities = false, bool ChangesManaRestriction = false, ContinuousEffect? Effect = null,
        bool Granted = false);
}
