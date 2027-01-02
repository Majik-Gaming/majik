using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Layers.Legacy;

/// <summary>Effective rows for the payment prefix and the facts a typed read can rely on.</summary>
internal sealed class ManaCharacteristics
{
    internal readonly record struct Effect(
        Selector? Selector, ObjectRef Source, PlayerRef? Controller, ImmutableArray<ObjectRef>? Locked,
        Sublayer Layer, CharacteristicSet Writes, CharacteristicSet Reads, bool Opaque,
        Quantity? Quantity = null, bool SwitchesPt = false, AbilityChange? AbilityEdit = null)
    {
        internal bool IsFixedSwitch => SwitchesPt && Locked is not null && !Opaque;

        internal AbilityUncertainty UncertainAbilities => (Writes & CharacteristicSet.Abilities) == 0
            ? AbilityUncertainty.None
            : AbilityEdit switch
            {
                AbilityChange.AddAbilities add => UncertaintyOf(PaymentSights.Of(add.Added)),
                AbilityChange.RemoveKeywordAbility { Keyword: var keyword } =>
                    string.Equals(keyword, "Haste", StringComparison.OrdinalIgnoreCase)
                        ? AbilityUncertainty.Haste : AbilityUncertainty.None,
                _ => AbilityUncertainty.NonKeyword | AbilityUncertainty.Haste,
            };

        // Which static and activated abilities the row has, and whether it has haste. A grant that may give the
        // first kind may give haste too. A trigger uses the stack and changes neither.
        private static AbilityUncertainty UncertaintyOf(PaymentSight sight) =>
            (sight & (PaymentSight.Activated | PaymentSight.ManaTrigger | PaymentSight.Static)) != 0
                ? AbilityUncertainty.NonKeyword | AbilityUncertainty.Haste
                : (sight & PaymentSight.Haste) != 0 ? AbilityUncertainty.Haste : AbilityUncertainty.None;
    }

    [Flags]
    internal enum AbilityUncertainty : byte { None = 0, NonKeyword = 1, Haste = 2 }

    private const CharacteristicSet Pt = CharacteristicSet.Power | CharacteristicSet.Toughness;
    private readonly CharacteristicSet[]? _uncertain;
    private readonly AbilityUncertainty[]? _uncertainAbilities;
    private CharacteristicSet _uncertainAnywhere;

    internal ManaCharacteristics(LegacyCapture capture, Sublayer through, IReadOnlyList<Effect> opaque)
    {
        View = LayerEngine.ComputeThrough(capture.Board, capture.Effects, through);
        var effects = new List<Effect>(opaque);
        foreach (var effect in capture.Effects)
            Describe(effect.Def, effect.Source, effect.Controller, effect.Locked, effects, through);
        for (var i = 0; i < View.Board.Objects.Length; i++)
        {
            var obj = View.Board.Objects[i];
            DescribeStatics(obj.Printed.Abilities, obj.Ref, obj.Zone, effects, through);
            foreach (var gained in View.Row(i).Abilities)
                if (!obj.Printed.Abilities.Contains(gained) && gained.Def is AbilityDef.Static effect
                    && effect.FunctionsWhileIn(obj.Zone))
                    Describe(effect.Effect, obj.Ref, null, null, effects, through);
        }
        if (!effects.Any(effect => effect.Opaque)) return;

        _uncertain = new CharacteristicSet[View.Board.Objects.Length];
        _uncertainAbilities = new AbilityUncertainty[View.Board.Objects.Length];
        // Layer 7d follows every other P/T writer. A switch with a fixed set
        // exchanges the two facts, including their certainty. When a switch
        // can itself depend on unknown characteristics, keep both possible.
        var fixedSwitches = effects.All(effect => effect.Layer != Sublayer.PtSwitch || effect.IsFixedSwitch);
        // A missing writer can change another writer's selected set, result or existence.
        // This closure only adds uncertainty. The real layer pass still decides known values and order.
        bool changed;
        do
        {
            changed = false;
            foreach (var effect in effects)
            {
                if (fixedSwitches && effect.IsFixedSwitch) continue;
                var abilities = effect.UncertainAbilities;
                for (var i = 0; i < _uncertain.Length; i++)
                {
                    if (((effect.Writes & ~_uncertain[i]) == 0 && (abilities & ~_uncertainAbilities[i]) == 0)
                        || !CouldReach(effect, i)) continue;
                    var source = effect.Source;
                    var actorUncertain = !effect.Controller.HasValue
                        && (!IsKnown(source, CharacteristicSet.Controller)
                            || !AbilityIsKnown(source, AbilityUncertainty.NonKeyword));
                    var controller = ScopeController(effect);
                    var selectionUncertain = effect.Locked is null && FilterOf(effect.Selector) is { } filter
                        && FilterReadsUnknown(filter, i, source, controller);
                    var valueUncertain = effect.SwitchesPt && !IsKnown(i, Pt)
                        || (effect.Quantity is { } quantity
                            ? QuantityReadsUnknown(quantity, source, controller)
                            : (_uncertainAnywhere & effect.Reads) != 0);
                    if (!effect.Opaque && !actorUncertain && !selectionUncertain
                        && !valueUncertain) continue;
                    _uncertain[i] |= effect.Writes;
                    _uncertainAnywhere |= effect.Writes;
                    _uncertainAbilities[i] |= abilities;
                    changed = true;
                }
            }
        } while (changed);

        if (fixedSwitches)
        {
            var switched = false;
            foreach (var effect in effects)
                if (effect.IsFixedSwitch && effect.Locked is { } targets)
                    foreach (var target in targets)
                        if (View.Board.IndexOf(target) is >= 0 and var index)
                        {
                            var before = _uncertain[index];
                            if ((before & Pt) == CharacteristicSet.None) continue;
                            _uncertain[index] = (before & ~Pt)
                                | ((before & CharacteristicSet.Power) != 0 ? CharacteristicSet.Toughness : CharacteristicSet.None)
                                | ((before & CharacteristicSet.Toughness) != 0 ? CharacteristicSet.Power : CharacteristicSet.None);
                            switched = true;
                        }
            if (switched) _uncertainAnywhere = _uncertain.Aggregate(CharacteristicSet.None, (all, row) => all | row);
        }
    }

    internal CharacteristicsView View { get; }

    internal bool IsKnown(ObjectRef obj, CharacteristicSet facts)
    {
        var i = View.Board.IndexOf(obj);
        return i < 0 || IsKnown(i, facts);
    }

    internal bool IsKnown(int i, CharacteristicSet facts) => _uncertain is null || (_uncertain[i] & facts) == 0;

    // An uncertain keyword grant can change a keyword predicate without taking
    // away a static or activated ability already present in the projected row.
    internal bool AbilityIsKnown(ObjectRef obj, AbilityUncertainty ability)
    {
        if (_uncertainAbilities is null) return true;
        var index = View.Board.IndexOf(obj);
        return index < 0 || (_uncertainAbilities[index] & ability) == 0;
    }

    internal bool? Matches(ObjectFilter filter, EffectScope scope, int i)
    {
        switch (filter)
        {
            case ObjectFilter.And(var first, var second):
                if (Matches(first, scope, i) is { } left) return left ? Matches(second, scope, i) : false;
                return Matches(second, scope, i) == false ? false : null;
            case ObjectFilter.Or(var first, var second):
                if (Matches(first, scope, i) is { } any) return any ? true : Matches(second, scope, i);
                return Matches(second, scope, i) == true ? true : null;
            case ObjectFilter.Not(var inner):
                return !Matches(inner, scope, i);
            case ObjectFilter.ReadAs(var player, var condition) when player != PlayerRef.DefendingPlayer:
                return Matches(condition, scope with { You = player }, i);
            case ObjectFilter.GraveyardQuantity(var count):
                return count.Measure.CanProjectMana(View.Board)
                    && !QuantityReadsUnknown(count.Measure, scope.Source, count.ReadsAnOpponent ? null : scope.You)
                    ? count.Meets(scope, View.Board.Objects[i].Ref)
                    : null;
            case ObjectFilter.YouControlOne(var matching):
                return AtLeast(matching, scope, 1, onlyYours: true);
            case ObjectFilter.YouControlSeveral(var count, var matching):
                return AtLeast(matching, scope, count, onlyYours: true);
            case ObjectFilter.AnyOnTheBattlefield(var matching):
                return AtLeast(matching, scope, 1, onlyYours: false);
            case ObjectFilter.WithAttached(var attachment):
                return AtLeast(attachment, scope, 1, onlyYours: false, attachedTo: View.Board.Objects[i].Ref);
            case ObjectFilter.YouControlTotalPowerAtLeast(var required):
                return ControlledPowerAtLeast(scope.You, required);
        }

        if (!filter.CanProjectMana) return null;
        if (FilterReadsUnknown(filter, i, scope.Source, scope.You)) return null;
        return filter.Matches(scope, View.Board.Objects[i], View.Row(i));
    }

    private bool? ControlledPowerAtLeast(PlayerRef player, int required)
    {
        long total = 0;
        foreach (var index in View.Board.IndexesIn(ZoneType.Battlefield))
        {
            var row = View.Row(index);
            var knownControl = IsKnown(index, CharacteristicSet.Controller);
            if (knownControl && row.Controller != player) continue;
            var knownTypes = IsKnown(index, CharacteristicSet.Types);
            if (knownTypes && !row.Types.Contains(CardType.Creature)) continue;
            if (!knownControl || !knownTypes || !IsKnown(index, CharacteristicSet.Power)) return null;
            total += row.Power ?? 0;
        }
        return total >= required;
    }

    private bool? AtLeast(ObjectFilter filter, EffectScope scope, int count, bool onlyYours, ObjectRef? attachedTo = null)
    {
        if (count <= 0) return true;
        var possible = 0;
        foreach (var index in View.Board.IndexesIn(ZoneType.Battlefield))
        {
            if (attachedTo is { } host && View.Board.Objects[index].AttachedTo != host) continue;
            var controlKnown = !onlyYours || IsKnown(index, CharacteristicSet.Controller);
            if (controlKnown && onlyYours && View.Row(index).Controller != scope.You) continue;
            var matches = Matches(filter, scope, index);
            if (matches is false) continue;
            if (matches == true && controlKnown)
            {
                if (--count == 0) return true;
            }
            else possible++;
        }
        return possible < count ? false : null;
    }

    private static ObjectFilter? FilterOf(Selector? selector) => selector switch
    {
        SourceSelector source => source.Filter,
        AttachedToSelector attached => attached.Filter,
        ZoneSelector zone => zone.Filter,
        _ => null,
    };

    private PlayerRef? ScopeController(Effect effect) => effect.Layer > Sublayer.Control
        ? effect.Controller ?? (IsKnown(effect.Source, CharacteristicSet.Controller) && View.TryGet(effect.Source, out var source)
            ? source.Controller : null)
        : null;

    private bool FilterReadsUnknown(ObjectFilter filter, int i, ObjectRef source, PlayerRef? you)
    {
        if ((_uncertainAnywhere & filter.Reads) == 0) return false;
        return filter switch
        {
            ObjectFilter.And(var first, var second) => FilterReadsUnknown(first, i, source, you) || FilterReadsUnknown(second, i, source, you),
            ObjectFilter.Or(var first, var second) => FilterReadsUnknown(first, i, source, you) || FilterReadsUnknown(second, i, source, you),
            ObjectFilter.Not(var inner) => FilterReadsUnknown(inner, i, source, you),
            ObjectFilter.ReadAs(var player, var inner) => FilterReadsUnknown(inner, i, source, you is null ? null : player),
            ObjectFilter.YouControlOne(var matching) => BattlefieldReadsUnknown(matching, source, you, onlyYours: true),
            ObjectFilter.YouControlSeveral(_, var matching) => BattlefieldReadsUnknown(matching, source, you, onlyYours: true),
            ObjectFilter.AnyOnTheBattlefield(var matching) => BattlefieldReadsUnknown(matching, source, you),
            ObjectFilter.YouControlTotalPowerAtLeast => BattlefieldReadsUnknown(null, source, you, onlyYours: true,
                rowReads: CharacteristicSet.Types | CharacteristicSet.Power),
            ObjectFilter.DevotionBelow => BattlefieldReadsUnknown(null, source, you, onlyYours: true, rowReads: CharacteristicSet.ManaCost),
            ObjectFilter.WithAttached(var attachment) => BattlefieldReadsUnknown(attachment, source, you,
                attachedTo: View.Board.Objects[i].Ref),
            ObjectFilter.LowerPowerThanSource or ObjectFilter.HigherPowerThanSource or ObjectFilter.SharesTheSourcesName =>
                !IsKnown(i, filter.Reads) || !IsKnown(source, filter.Reads),
            ObjectFilter.SharesTypeWithHost => !IsKnown(i, filter.Reads)
                || View.Board.Find(source)?.AttachedTo is { } host && !IsKnown(host, filter.Reads),
            ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasChosenCreatureType or ObjectFilter.HasChosenColor or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject
                or ObjectFilter.HasColor or ObjectFilter.WithKeyword or ObjectFilter.PowerCompared
                or ObjectFilter.PermanentManaValue or ObjectFilter.CardManaValue or ObjectFilter.ToughnessCompared or ObjectFilter.ColorsCounted or ObjectFilter.HasName or ObjectFilter.ExactPt or ObjectFilter.ControlledByYou
                or ObjectFilter.ControlledByAnOpponent =>
                !IsKnown(i, filter.Reads),
            _ => true,
        };
    }

    private bool BattlefieldReadsUnknown(ObjectFilter? filter, ObjectRef source, PlayerRef? you, bool onlyYours = false,
        ObjectRef? attachedTo = null, CharacteristicSet rowReads = CharacteristicSet.None)
    {
        foreach (var index in View.Board.IndexesIn(ZoneType.Battlefield))
        {
            if (attachedTo is { } host && View.Board.Objects[index].AttachedTo != host) continue;
            if (onlyYours && you is { } player && IsKnown(index, CharacteristicSet.Controller)
                && View.Row(index).Controller != player) continue;
            if (onlyYours && !IsKnown(index, CharacteristicSet.Controller)
                || !IsKnown(index, rowReads)
                || filter is not null && FilterReadsUnknown(filter, index, source, you)) return true;
        }
        return false;
    }

    private bool QuantityReadsUnknown(Quantity quantity, ObjectRef source, PlayerRef? you) => quantity switch
    {
        Quantity.Sum(var first, var second) => QuantityReadsUnknown(first, source, you) || QuantityReadsUnknown(second, source, you),
        Quantity.Negated(var inner) => QuantityReadsUnknown(inner, source, you),
        Quantity.AtLeastZero(var inner) => QuantityReadsUnknown(inner, source, you),
        Quantity.Product(var each, _) => QuantityReadsUnknown(each, source, you),
        Quantity.BasicLandTypesOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.Subtypes),
        Quantity.CountOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.None),
        Quantity.CardTypesOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.Types),
        Quantity.ManaValuesOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.ManaCost),
        Quantity.DistinctOf q => SelectedFactsUnknown(q.Selector, source, you, q.MeasuredCharacteristics),
        Quantity.GreatestManaValueOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.ManaCost),
        Quantity.TotalManaValueOf(var selector) => SelectedFactsUnknown(selector, source, you, CharacteristicSet.ManaCost),
        Quantity.GreatestPowerOf greatest => SelectedFactsUnknown(greatest.Selector, source, you, CharacteristicSet.Types
            | (greatest.Toughness ? CharacteristicSet.Toughness : CharacteristicSet.Power)),
        Quantity.GreatestCommanderManaValueOfYou => View.Board.Objects.Any(obj => obj.Commander
            && (you is null || obj.Owner == you) && !IsKnown(obj.Ref, CharacteristicSet.ManaCost)),
        _ => (_uncertainAnywhere & quantity.Reads) != 0,
    };

    private bool SelectedFactsUnknown(Selector selector, ObjectRef source, PlayerRef? you, CharacteristicSet reads)
    {
        var filter = FilterOf(selector);
        if (filter is null) return _uncertainAnywhere != CharacteristicSet.None;
        if (selector is ZoneSelector zone)
        {
            foreach (var index in View.Board.IndexesIn(zone.Zone))
                if (ReadsRow(index)) return true;
            return false;
        }
        var selected = selector is AttachedToSelector ? View.Board.Find(source)?.AttachedTo : source;
        return selected is { } obj && View.Board.IndexOf(obj) is >= 0 and var selectedIndex && ReadsRow(selectedIndex);

        bool ReadsRow(int i) => (you is not { } known || CouldControl(filter, known, i))
            && (!IsKnown(i, reads) || FilterReadsUnknown(filter, i, source, you));
    }

    private bool CouldReach(Effect effect, int i)
    {
        var obj = View.Board.Objects[i];
        if (effect.Locked is { } locked) return locked.Contains(obj.Ref);
        var filter = effect.Selector switch
        {
            SourceSelector self when obj.Ref == effect.Source => self.Filter,
            AttachedToSelector attached when View.Board.Find(effect.Source)?.AttachedTo == obj.Ref => attached.Filter,
            ZoneSelector zone when obj.Zone == zone.Zone => zone.Filter,
            SourceSelector or AttachedToSelector or ZoneSelector => null,
            _ => ObjectFilter.Any,
        };
        if (filter is null || !CouldMatchAtLayer(filter, effect.Layer, i)) return false;
        // A layer following control sees the same controller as the final view.
        // Types and other evolving fields cannot narrow an earlier effect's potential set here.
        return ScopeController(effect) is not { } controller || CouldControl(filter, controller, i);
    }

    // CR 613, 903.3. A selector cannot reach an object excluded by a fact
    // that is already settled at that layer, even if its other terms are opaque.
    private bool CouldMatchAtLayer(ObjectFilter filter, Sublayer layer, int index) => filter switch
    {
        ObjectFilter.And(var first, var second) => CouldMatchAtLayer(first, layer, index) && CouldMatchAtLayer(second, layer, index),
        ObjectFilter.Or(var first, var second) => CouldMatchAtLayer(first, layer, index) || CouldMatchAtLayer(second, layer, index),
        ObjectFilter.IsCommander => View.Board.Objects[index].Commander,
        ObjectFilter.HasName(var name) when layer > Sublayer.Text && IsKnown(index, CharacteristicSet.Name) =>
            View.Row(index).Names.Has(name),
        _ => true,
    };

    private bool CouldControl(ObjectFilter filter, PlayerRef controller, int i) => filter switch
    {
        ObjectFilter.And(var first, var second) => CouldControl(first, controller, i) && CouldControl(second, controller, i),
        ObjectFilter.Or(var first, var second) => CouldControl(first, controller, i) || CouldControl(second, controller, i),
        ObjectFilter.ControlledByYou => !IsKnown(i, CharacteristicSet.Controller) || View.Row(i).Controller == controller,
        ObjectFilter.OwnedByTheController => View.Board.Objects[i].Owner == controller,
        _ => true,
    };

    private void Describe(ContinuousEffectDef definition, ObjectRef source, PlayerRef? you,
        ImmutableArray<ObjectRef>? locked, List<Effect> effects, Sublayer through)
    {
        foreach (var part in definition.Parts)
        {
            if (part.Sublayer > through) continue;
            var unknownSelector = locked is null && !definition.Affects.CanProjectMana;
            if (FormulaOf(part) is { } formula)
            {
                AddQuantity(formula.Power, CharacteristicSet.Power);
                AddQuantity(formula.Toughness, CharacteristicSet.Toughness);
            }
            else if (part.Changes != CharacteristicSet.None)
                effects.Add(new(definition.Affects, source, you, locked, part.Sublayer, part.Changes, part.Reads,
                    Opaque: unknownSelector || part is LayerPart.Text, SwitchesPt: part is LayerPart.PtSwitch,
                    AbilityEdit: (part as LayerPart.Abilities)?.Change));

            // Copy and grant parts can carry another object's static abilities.
            if (part is LayerPart.Copy copy && locked is { } recipients)
                foreach (var recipient in recipients)
                    DescribeStatics(copy.Spec.Values.Abilities, recipient, ZoneType.Battlefield, effects, through);
            if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                foreach (var gained in grant.Added.OfType<AbilityDef.Static>())
                    effects.Add(new(null, source, you, null, part.Sublayer,
                        gained.Effect.Parts.Where(child => child.Sublayer <= through)
                            .Aggregate(CharacteristicSet.None, (all, child) => all | child.Changes),
                        CharacteristicSet.Abilities, Opaque: false));

            void AddQuantity(Quantity? value, CharacteristicSet field)
            {
                if (value is null) return;
                effects.Add(new(definition.Affects, source, you, locked, part.Sublayer, field, value.Reads,
                    Opaque: unknownSelector || !value.CanProjectMana(View.Board), Quantity: value));
            }
        }
    }

    private void DescribeStatics(IEnumerable<AbilityInstance> abilities, ObjectRef bearer, ZoneType zone,
        List<Effect> effects, Sublayer through)
    {
        foreach (var ability in abilities)
            if (ability.Def is AbilityDef.Static effect && effect.FunctionsWhileIn(zone))
                Describe(effect.Effect, bearer, null, null, effects, through);
    }

    internal static PtFormula? FormulaOf(LayerPart part) => part switch
    {
        LayerPart.PtCda cda => cda.Formula,
        LayerPart.PtSet set => set.Formula,
        LayerPart.PtModify modify => modify.Delta,
        _ => null,
    };
}
