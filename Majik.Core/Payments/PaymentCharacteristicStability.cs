using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Targeting;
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
        bool exactAbilities = false, bool haste = false, IReadOnlySet<ICard>? departures = null, bool manaTriggers = false)
    {
        if (payer.Game is not { } game) return true;
        var hasDepartures = departures is { Count: > 0 };
        var effects = game.Services.Effects.RegisteredEffects
            .Where(effect => CouldApply(effect, departures))
            .Select(effect => (Effect: effect, Definition: (effect as IDefinedEffect)?.Def ?? effect.PaymentFootprint))
            .ToArray();
        Dictionary<ICard, CharacteristicSet>? writesByDeparture = null;
        var writers = new List<Writer>();
        foreach (var (effect, definition) in effects)
        {
            if (definition is null) return false;
            var anchor = (effect as IDefinedEffect)?.Anchor ?? effect.Source;
            var source = (effect as StaticAbilityEffect)?.StaticSource ?? anchor;
            var legacyRead = effect.PaymentRead;
            var opaque = legacyRead is null && (effect is not IDefinedEffect && effect.PaymentDefinition is null
                || effect is DefinedStaticEffect { SelfGrant: not null }
                || DefinedEffects.GrantOf(effect)?.While is not null)
                || DefinedEffects.GrantOf(effect) is { BuiltFrom: not null } or { Candidates: not null };
            var leaves = Departs(source) || Departs(effect.PaymentRecipient)
                || effect.RequiredAbility is { } required && Departs(required.Card)
                || hasDepartures && effect.TrackedCards.Any(Departs);
            AddDefinition(definition, anchor, opaque || leaves || LegacyReadVaries(legacyRead, anchor),
                legacyRead?.Reads ?? CharacteristicSet.None, (effect as DefinedEffect)?.Condition);
        }

        // Legacy callbacks have a known write even when their inputs are opaque.
        // A creature's typed characteristic-defining count is the same read as a layer 7a formula.
        if ((changes & PaymentReadInputs.Counters) != 0)
            writers.Add(new(PowerAndToughness, CharacteristicSet.None, Varies: true));
        foreach (var card in game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>())
        {
            if (card.PowerToughnessModifier is { } modifier) AddLegacyPower(modifier.PaymentRead, card);
            if (card.CharacteristicPowerToughness is not { } cda) continue;
            if (cda.SourceIndependentCount is { } count)
                writers.Add(new(PowerAndToughness, count.Reads, QuantityVaries(count, card)));
            else AddLegacyPower(cda.PaymentRead, card);
        }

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
                if ((writer.Writes & reads) != 0 || exactAbilities && writer.ChangesExactAbilities
                    || haste && writer.ChangesHaste || manaTriggers && writer.ChangesManaTriggers
                    || writer.ChangesManaRestriction)
                    return false;
                varying |= writer.Writes;
                // These writes can change whether any static ability, including
                // one with a P/T callback, exists on a source (CR 613.6).
                if (writer.ChangesStaticAbilities) varying = CharacteristicSet.All;
            }
        } while (before != varying);
        return (reads & varying) == 0;

        bool Departs(ICard? card) => card is not null && departures?.Contains(card) == true;

        void AddLegacyPower(PaymentCharacteristicRead? read, Permanent card) =>
            writers.Add(new(PowerAndToughness, read?.Reads ?? CharacteristicSet.None,
                read is null || LegacyReadVaries(read, card)));

        bool LegacyReadVaries(PaymentCharacteristicRead? read, Permanent? anchor) => read is not null
            && ((read.Inputs & changes) != 0 || read.Objects is { } objects && SelectorVaries(objects, anchor));

        void AddDefinition(ContinuousEffectDef definition, Permanent? anchor, bool varies,
            CharacteristicSet legacyReads = CharacteristicSet.None, BoundDuration? bound = null)
        {
            var selectionReads = (definition.Affects is ViewSelector view ? view.Reads : CharacteristicSet.All)
                | CharacteristicSet.Controller | legacyReads;
            varies |= SelectorVaries(definition.Affects, anchor);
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
                        _ => CharacteristicSet.None,
                    };
                }
            }

            foreach (var part in definition.Parts)
            {
                var writes = part.Changes;
                var (exact, writesHaste, triggers, statics) = AbilityWrites(part);
                var restrictsMana = part is LayerPart.Rule { Change: RuleChange.CantActivate { ExcludesManaAbilities: false } };
                if (writes == CharacteristicSet.None && !restrictsMana) continue;
                var formula = ManaCharacteristics.FormulaOf(part);
                writers.Add(new(writes, selectionReads | part.Reads,
                    varies || part is LayerPart.Opaque or LayerPart.Text
                        || QuantityVaries(formula?.Power, anchor) || QuantityVaries(formula?.Toughness, anchor),
                    exact, writesHaste, triggers, statics, restrictsMana));

                foreach (var ability in StaticAbilitiesOf(part))
                    AddDefinition(ability.Effect, null, varies || hasDepartures);
            }
        }

        bool SelectorVaries(Selector selector, Permanent? anchor) => selector switch
        {
            SourceSelector source => Departs(anchor) || FilterVaries(source.Filter),
            AttachedToSelector attached => Departs(anchor?.AttachedTo) || FilterVaries(attached.Filter),
            ZoneSelector zone => FilterVaries(zone.Filter) || hasDepartures
                && (zone.Zone != ZoneType.Battlefield || DepartureCanMatch(zone.Filter)),
            _ => true,
        };

        bool FilterVaries(ObjectFilter filter) =>
            !filter.CanProjectMana || (ManaRead.InputsOf(filter) & changes) != 0
            || hasDepartures && ReadsDepartingObjects(filter);

        bool ReadsDepartingObjects(ObjectFilter filter) => filter switch
        {
            ObjectFilter.And(var first, var second) => ReadsDepartingObjects(first) || ReadsDepartingObjects(second),
            ObjectFilter.Or(var first, var second) => ReadsDepartingObjects(first) || ReadsDepartingObjects(second),
            ObjectFilter.Not(var inner) => ReadsDepartingObjects(inner),
            ObjectFilter.ReadAs(_, var inner) => ReadsDepartingObjects(inner),
            ObjectFilter.YouControlOne(var inner) => DepartureCanMatch(inner) || ReadsDepartingObjects(inner),
            ObjectFilter.YouControlSeveral(_, var inner) => DepartureCanMatch(inner) || ReadsDepartingObjects(inner),
            ObjectFilter.AnyOnTheBattlefield(var inner) => DepartureCanMatch(inner) || ReadsDepartingObjects(inner),
            ObjectFilter.YouControlTotalPowerAtLeast => DepartureCanMatch(ObjectFilter.Is(CardType.Creature)),
            ObjectFilter.WithAttached or ObjectFilter.DevotionBelow or ObjectFilter.IsTheAttachedHost
                or ObjectFilter.SourceIsAttached or ObjectFilter.SharesTypeWithHost => true,
            _ => false,
        };

        bool DepartureCanMatch(ObjectFilter filter) => departures!.Any(card => CouldMatch(filter, card));

        bool CouldMatch(ObjectFilter filter, ICard card) => filter switch
        {
            ObjectFilter.And(var first, var second) => CouldMatch(first, card) && CouldMatch(second, card),
            ObjectFilter.Or(var first, var second) => CouldMatch(first, card) || CouldMatch(second, card),
            // An opening type can exclude a candidate only if no layer writes
            // that field, including at an intermediate layer (CR 613.6).
            ObjectFilter.HasCardType type when (PossibleWritesOn(card) & type.Reads) == 0 =>
                CurrentTypes.HasType(card, type.Type),
            ObjectFilter.HasCardSubtype subtype when (PossibleWritesOn(card)
                & (subtype.Reads | CharacteristicSet.Types | CharacteristicSet.Abilities)) == 0 =>
                CurrentTypes.HasSubtype(card, subtype.Subtype),
            _ => true,
        };

        CharacteristicSet PossibleWritesOn(ICard card)
        {
            if (writesByDeparture?.TryGetValue(card, out var prior) == true) return prior;
            var fields = CharacteristicSet.None;
            foreach (var (effect, definition) in effects)
            {
                if (definition is null) return CharacteristicSet.All;
                // An attachment's direct static effect applies only to its host
                // (CR 611.3a). A static ability it grants may write elsewhere.
                var affectsAnotherHost = effect is DefinedStaticEffect { Anchor.AttachedTo: { } host }
                    && definition.Affects is AttachedToSelector && !ReferenceEquals(host, card);
                foreach (var part in definition.Parts)
                    if (!affectsAnotherHost || StaticAbilitiesOf(part).Any())
                        fields |= PossibleWrites(part);
            }
            (writesByDeparture ??= new(ReferenceEqualityComparer.Instance)).Add(card, fields);
            return fields;
        }

        bool QuantityVaries(Quantity? quantity, Permanent? anchor) => quantity switch
        {
            null or Quantity.Constant => false,
            Quantity.CountOf count => SelectorVaries(count.Selector, anchor),
            Quantity.CardTypesOf types => SelectorVaries(types.Selector, anchor),
            Quantity.GreatestPowerOf greatest => SelectorVaries(greatest.Selector, anchor),
            Quantity.GreatestManaValueOf greatest => SelectorVaries(greatest.Selector, anchor),
            Quantity.Negated(var operand) => QuantityVaries(operand, anchor),
            Quantity.Sum(var left, var right) => QuantityVaries(left, anchor) || QuantityVaries(right, anchor),
            Quantity.UnspentMana => changes.HasFlag(PaymentReadInputs.UnspentMana),
            Quantity.LifeOfYou => changes.HasFlag(PaymentReadInputs.Life),
            Quantity.SourceCounterCount or Quantity.BandedByCounters => changes.HasFlag(PaymentReadInputs.Counters),
            Quantity.GreatestCommanderManaValueOfYou => hasDepartures && departures!.Any(game.Commanders.IsCommander),
            _ => true,
        };
    }

    private static bool CouldApply(ContinuousEffect effect, IReadOnlySet<ICard>? departures)
    {
        if (!effect.ChangesCharacteristics && effect is not IDefinedEffect) return false;
        return effect is StaticAbilityEffect { StaticSource: { } source } stat
            ? source.Zone == stat.StaticSourceZone || departures?.Contains(source) == true
            : !effect.HasEnded();
    }

    private static IEnumerable<AbilityDef.Static> StaticAbilitiesOf(LayerPart part) => part switch
    {
        LayerPart.Abilities { Change: AbilityChange.AddAbilities add } => add.Added.OfType<AbilityDef.Static>(),
        LayerPart.Copy copy => copy.Spec.Values.Abilities.Select(ability => ability.Def).OfType<AbilityDef.Static>(),
        _ => [],
    };

    private static CharacteristicSet PossibleWrites(LayerPart part) => part.Changes | StaticAbilitiesOf(part)
        .SelectMany(ability => ability.Effect.Parts).Aggregate(CharacteristicSet.None, (fields, child) => fields | PossibleWrites(child));

    private static (bool Exact, bool Haste, bool ManaTriggers, bool StaticAbilities) AbilityWrites(LayerPart part) => part switch
    {
        LayerPart.Abilities { Change: AbilityChange.AddAbilities add } =>
            (add.Added.Any(ability => ability is not AbilityDef.Keyword),
                add.Added.OfType<AbilityDef.Keyword>().Any(keyword => IsHaste(keyword.Name)),
                add.Added.Any(ability => ability is not (AbilityDef.Keyword or AbilityDef.Activated or AbilityDef.BasicLandMana)),
                add.Added.Any(ability => ability is AbilityDef.Static or AbilityDef.Other)),
        LayerPart.Abilities { Change: AbilityChange.RemoveKeywordAbility remove } => (false, IsHaste(remove.Keyword), false, false),
        _ => (part.Changes & CharacteristicSet.Abilities) != 0 ? (true, true, true, true) : default,
    };

    private static bool IsHaste(string keyword) => string.Equals(keyword, "Haste", StringComparison.OrdinalIgnoreCase);

    private readonly record struct Writer(CharacteristicSet Writes, CharacteristicSet Reads, bool Varies,
        bool ChangesExactAbilities = false, bool ChangesHaste = false, bool ChangesManaTriggers = false,
        bool ChangesStaticAbilities = false, bool ChangesManaRestriction = false);
}
