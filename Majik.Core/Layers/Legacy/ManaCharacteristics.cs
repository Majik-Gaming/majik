using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Layers.Legacy;

/// <summary>Effective rows for the payment prefix and the facts a typed read can rely on.</summary>
internal sealed class ManaCharacteristics
{
    internal readonly record struct Effect(
        Selector? Selector, ObjectRef Source, PlayerRef? Controller, ImmutableArray<ObjectRef>? Locked,
        Sublayer Layer, CharacteristicSet Writes, CharacteristicSet Reads, bool Opaque);

    private readonly CharacteristicSet[]? _uncertain;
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
        // A missing writer can change another writer's selected set, result or existence.
        // This closure only adds uncertainty. The real layer pass still decides known values and order.
        bool changed;
        do
        {
            changed = false;
            foreach (var effect in effects)
                for (var i = 0; i < _uncertain.Length; i++)
                {
                    if ((effect.Writes & ~_uncertain[i]) == 0 || !CouldReach(effect, i)) continue;
                    var source = effect.Source;
                    var actorUncertain = !effect.Controller.HasValue
                        && !IsKnown(source, CharacteristicSet.Abilities | CharacteristicSet.Controller);
                    var selectionUncertain = effect.Locked is null && effect.Selector is ViewSelector selector
                        && (selector.Reads & (ReadOnlyRecipient(selector) ? _uncertain[i] : _uncertainAnywhere)) != 0;
                    if (!effect.Opaque && !actorUncertain && !selectionUncertain
                        && (effect.Reads & _uncertainAnywhere) == 0) continue;
                    _uncertain[i] |= effect.Writes;
                    _uncertainAnywhere |= effect.Writes;
                    changed = true;
                }
        } while (changed);
    }

    internal CharacteristicsView View { get; }

    internal bool IsKnown(ObjectRef obj, CharacteristicSet facts)
    {
        var i = View.Board.IndexOf(obj);
        return i < 0 || IsKnown(i, facts);
    }

    internal bool IsKnown(int i, CharacteristicSet facts) => _uncertain is null || (_uncertain[i] & facts) == 0;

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
            case ObjectFilter.YouControlOne(var matching):
                return AtLeast(matching, scope, 1, onlyYours: true);
            case ObjectFilter.YouControlSeveral(var count, var matching):
                return AtLeast(matching, scope, count, onlyYours: true);
            case ObjectFilter.AnyOnTheBattlefield(var matching):
                return AtLeast(matching, scope, 1, onlyYours: false);
            case ObjectFilter.WithAttached(var attachment):
                return AtLeast(attachment, scope, 1, onlyYours: false, attachedTo: View.Board.Objects[i].Ref);
        }

        if (!filter.CanProjectMana) return null;
        var reads = filter.Reads;
        if (ReadOnlyRecipient(filter) ? !IsKnown(i, reads) : (_uncertainAnywhere & reads) != 0) return null;
        return filter.Matches(scope, View.Board.Objects[i], View.Row(i));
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

    private static bool ReadOnlyRecipient(ViewSelector selector) => selector switch
    {
        SourceSelector source => ReadOnlyRecipient(source.Filter),
        AttachedToSelector attached => ReadOnlyRecipient(attached.Filter),
        ZoneSelector zone => ReadOnlyRecipient(zone.Filter),
        _ => false,
    };

    private static bool ReadOnlyRecipient(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var first, var second) => ReadOnlyRecipient(first) && ReadOnlyRecipient(second),
        ObjectFilter.Or(var first, var second) => ReadOnlyRecipient(first) && ReadOnlyRecipient(second),
        ObjectFilter.Not(var inner) => ReadOnlyRecipient(inner),
        _ => filter.Reads == CharacteristicSet.None
            || filter is ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
                or ObjectFilter.HasColor or ObjectFilter.WithKeyword or ObjectFilter.PowerCompared
                or ObjectFilter.PermanentManaValue or ObjectFilter.HasName or ObjectFilter.ExactPt or ObjectFilter.ControlledByYou,
    };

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
        if (filter is null) return false;
        // A layer following control sees the same controller as the final view.
        // Types and other evolving fields cannot narrow an earlier effect's potential set here.
        var controller = effect.Controller
            ?? (IsKnown(effect.Source, CharacteristicSet.Controller) && View.TryGet(effect.Source, out var source)
                ? source.Controller : null);
        return effect.Layer <= Sublayer.Control || controller is null || CouldControl(filter, controller.Value, i);
    }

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
            var unknown = locked is null && !definition.Affects.CanProjectMana ? part.Changes : UnknownFrom(part);
            if (unknown != CharacteristicSet.None)
                effects.Add(new(definition.Affects, source, you, locked, part.Sublayer, unknown, part.Reads, Opaque: true));
            if ((part.Changes & ~unknown) != 0)
                effects.Add(new(definition.Affects, source, you, locked, part.Sublayer, part.Changes & ~unknown, part.Reads, Opaque: false));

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
        }
    }

    private void DescribeStatics(IEnumerable<AbilityInstance> abilities, ObjectRef bearer, ZoneType zone,
        List<Effect> effects, Sublayer through)
    {
        foreach (var ability in abilities)
            if (ability.Def is AbilityDef.Static effect && effect.FunctionsWhileIn(zone))
                Describe(effect.Effect, bearer, null, null, effects, through);
    }

    private CharacteristicSet UnknownFrom(LayerPart part)
    {
        if (part is LayerPart.Text) return part.Changes;
        var formula = part switch
        {
            LayerPart.PtCda cda => cda.Formula,
            LayerPart.PtSet set => set.Formula,
            LayerPart.PtModify modify => modify.Delta,
            _ => null,
        };
        return (formula?.Power is { } power && !power.CanProjectMana(View.Board) ? CharacteristicSet.Power : CharacteristicSet.None)
            | (formula?.Toughness is { } toughness && !toughness.CanProjectMana(View.Board)
                ? CharacteristicSet.Toughness : CharacteristicSet.None);
    }
}
