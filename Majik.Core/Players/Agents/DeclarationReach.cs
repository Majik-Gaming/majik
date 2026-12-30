using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>How far one creature's attack or block reaches through the continuous effects of a board (CR 611.3a, 613.8):
/// whether it changes that creature alone, so that a forecast can read each creature by what it declares itself.
/// <para>A kind of filter, quantity or part this file doesn't name counts as one that reaches others. That costs the
/// forecast passes, never the right number.</para></summary>
internal static class DeclarationReach
{
    // What an ability that asks about a declaration may change, and so what may differ from one declaration to the next.
    private const CharacteristicSet Variable =
        CharacteristicSet.Abilities | CharacteristicSet.Power | CharacteristicSet.Toughness;

    /// <summary>No permanent's characteristics hang on what another one declares.</summary>
    internal static bool EndsAtItsOwnPermanent(LegacyCapture capture)
    {
        foreach (var effect in EffectsOf(capture))
            if (!EndsAtItsOwnPermanent(effect)) return false;
        return true;
    }

    /// <summary>Whether an effect asks how many permanents there are, or whether there is one, so that any creature that
    /// leaves can change another.</summary>
    internal static bool CountsPermanents(LegacyCapture capture) => EffectsOf(capture).Any(CountsPermanents);

    /// <summary>Whether an effect of one of the permanents in <paramref name="leaving"/> applies to something else.</summary>
    internal static bool ReachesOthers(LegacyCapture capture, IReadOnlySet<ObjectRef> leaving)
    {
        foreach (var effect in capture.Effects)
            if (leaving.Contains(effect.Source) && effect.Def.Affects is not SourceSelector) return true;
        foreach (var row in capture.Board.Objects)
            if (leaving.Contains(row.Ref))
                foreach (var ability in row.Printed.Abilities)
                    if (ability.Def is AbilityDef.Static { Effect.Affects: not SourceSelector }) return true;
        return false;
    }

    private static IEnumerable<ContinuousEffectDef> EffectsOf(LegacyCapture capture)
    {
        foreach (var effect in capture.Effects) yield return effect.Def;
        foreach (var row in capture.Board.Objects)
            foreach (var ability in row.Printed.Abilities)
                if (ability.Def is AbilityDef.Static stat) yield return stat.Effect;
    }

    private static bool EndsAtItsOwnPermanent(ContinuousEffectDef effect)
    {
        if (FilterOf(effect.Affects) is not { } filter || AsksAnother(filter, effect.Affects is SourceSelector)) return false;
        var varies = Varies(filter);
        foreach (var part in effect.Parts)
        {
            if (FormulaOf(part) is { } formula && !(IsSettled(formula.Power) && IsSettled(formula.Toughness))) return false;
            foreach (var granted in PaymentCharacteristicStability.StaticAbilitiesOf(part))
                if (varies || !EndsAtItsOwnPermanent(granted.Effect)) return false;
            if (varies && ((part.Changes & ~Variable) != 0
                || part is LayerPart.Abilities { Change: not AbilityChange.AddAbilities })) return false;
        }
        return true;
    }

    internal static bool CountsPermanents(ContinuousEffectDef effect) =>
        FilterOf(effect.Affects) is not { } filter || Counts(filter)
        || effect.Parts.Any(part => FormulaOf(part) is { } formula && (Counts(formula.Power) || Counts(formula.Toughness))
            || PaymentCharacteristicStability.StaticAbilitiesOf(part).Any(granted => CountsPermanents(granted.Effect)));

    private static ObjectFilter? FilterOf(Selector selector) => selector switch
    {
        SourceSelector source => source.Filter,
        AttachedToSelector attached => attached.Filter,
        ZoneSelector zone => zone.Filter,
        _ => null,
    };

    private static PtFormula? FormulaOf(LayerPart part) => part switch
    {
        LayerPart.PtCda(var formula) => formula,
        LayerPart.PtSet(var formula) => formula,
        LayerPart.PtModify(var formula) => formula,
        _ => null,
    };

    // The answer about an object can change with what that object declares.
    private static bool Varies(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => Varies(a) || Varies(b),
        ObjectFilter.Or(var a, var b) => Varies(a) || Varies(b),
        ObjectFilter.Not(var a) => Varies(a),
        ObjectFilter.ReadAs(_, var a) => Varies(a),
        ObjectFilter.SourceMatches(var a) => Varies(a),
        ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.IsAttackingAlone
            or ObjectFilter.Blocking or ObjectFilter.IsBlockedNow or ObjectFilter.BlocksSource => true,
        _ => (filter.Reads & Variable) != 0,
    };

    // The answer about an object can change with what a different object declares.
    private static bool AsksAnother(ObjectFilter filter, bool ofTheSource) => filter switch
    {
        ObjectFilter.And(var a, var b) => AsksAnother(a, ofTheSource) || AsksAnother(b, ofTheSource),
        ObjectFilter.Or(var a, var b) => AsksAnother(a, ofTheSource) || AsksAnother(b, ofTheSource),
        ObjectFilter.Not(var a) => AsksAnother(a, ofTheSource),
        ObjectFilter.ReadAs(_, var a) => AsksAnother(a, ofTheSource),
        ObjectFilter.SourceMatches(var a) => !ofTheSource && Varies(a) || AsksAnother(a, ofTheSource: true),
        ObjectFilter.WithAttached(var a) => Varies(a) || AsksAnother(a, ofTheSource: false),
        ObjectFilter.YouControlOne(var a) => Varies(a) || AsksAnother(a, ofTheSource: false),
        ObjectFilter.YouControlSeveral(_, var a) => Varies(a) || AsksAnother(a, ofTheSource: false),
        ObjectFilter.AnyOnTheBattlefield(var a) => Varies(a) || AsksAnother(a, ofTheSource: false),
        // About the object itself, about its source's counters or attachment, or about players and other zones.
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.HasColor or ObjectFilter.ColorsCounted or ObjectFilter.WithKeyword or ObjectFilter.HasName
            or ObjectFilter.HasChosenCreatureType or ObjectFilter.HasChosenColor or ObjectFilter.IsHistoricObject or ObjectFilter.PermanentManaValue
            or ObjectFilter.CardManaValue or ObjectFilter.PowerCompared or ObjectFilter.ToughnessCompared or ObjectFilter.ExactPt
            or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent or ObjectFilter.OwnedByTheController
            or ObjectFilter.NotTheSource or ObjectFilter.IsAToken or ObjectFilter.IsMonstrous or ObjectFilter.IsCommander
            or ObjectFilter.EnteredThisTurn or ObjectFilter.WithCounters or ObjectFilter.SourceCounters
            or ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.Blocking or ObjectFilter.IsBlockedNow
            or ObjectFilter.InYourTurn or ObjectFilter.InAnotherTurn or ObjectFilter.NoSpellCastByYouThisTurn
            or ObjectFilter.NonlandEntriesForYou or ObjectFilter.YouHavePoison or ObjectFilter.YouHoldTheBlessing
            or ObjectFilter.YouHoldTheCrown or ObjectFilter.YouAreAtMaxSpeed or ObjectFilter.GraveyardQuantity
            or ObjectFilter.ExiledWithIt or ObjectFilter.DevotionBelow or ObjectFilter.UnspentManaBelow
            or ObjectFilter.IsAttachedToTheSource or ObjectFilter.IsTheAttachedHost or ObjectFilter.SourceIsAttached
            or ObjectFilter.SharesTypeWithHost or ObjectFilter.SharesTheSourcesName => false,
        _ => true,
    };

    // The number is the same whatever is declared.
    private static bool IsSettled(Quantity? quantity) => quantity switch
    {
        null or Quantity.Constant or Quantity.LifeOfYou or Quantity.UnspentMana or Quantity.SourceCounterCount
            or Quantity.BandedByCounters or Quantity.GreatestCommanderManaValueOfYou or Quantity.OfLastExiled => true,
        Quantity.CountOf(var objects) => IsSettled(objects),
        Quantity.CardTypesOf(var objects) => IsSettled(objects),
        Quantity.GreatestManaValueOf(var objects) => IsSettled(objects),
        Quantity.TotalManaValueOf(var objects) => IsSettled(objects),
        Quantity.ManaValuesOf(var objects) => IsSettled(objects),
        Quantity.BasicLandTypesOf(var objects) => IsSettled(objects),
        Quantity.DistinctOf(var objects, _) => IsSettled(objects),
        Quantity.Sum(var a, var b) => IsSettled(a) && IsSettled(b),
        Quantity.Product(var a, _) => IsSettled(a),
        Quantity.Negated(var a) => IsSettled(a),
        Quantity.AtLeastZero(var a) => IsSettled(a),
        _ => false,
    };

    private static bool IsSettled(Selector selector) => selector is ZoneSelector(var zone, var filter)
        && !AsksAnother(filter, ofTheSource: false) && (zone != ZoneType.Battlefield || !Varies(filter));

    private static bool Counts(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => Counts(a) || Counts(b),
        ObjectFilter.Or(var a, var b) => Counts(a) || Counts(b),
        ObjectFilter.Not(var a) => Counts(a),
        ObjectFilter.ReadAs(_, var a) => Counts(a),
        ObjectFilter.SourceMatches(var a) => Counts(a),
        ObjectFilter.DevotionBelow => true,
        _ => AsksAnother(filter, ofTheSource: true) || filter is ObjectFilter.WithAttached or ObjectFilter.YouControlOne
            or ObjectFilter.YouControlSeveral or ObjectFilter.AnyOnTheBattlefield,
    };

    private static bool Counts(Quantity? quantity) => quantity switch
    {
        null or Quantity.Constant or Quantity.LifeOfYou or Quantity.UnspentMana or Quantity.SourceCounterCount
            or Quantity.BandedByCounters or Quantity.OfLastExiled => false,
        Quantity.CountOf(ZoneSelector { Zone: not ZoneType.Battlefield })
            or Quantity.CardTypesOf(ZoneSelector { Zone: not ZoneType.Battlefield })
            or Quantity.ManaValuesOf(ZoneSelector { Zone: not ZoneType.Battlefield }) => false,
        Quantity.Sum(var a, var b) => Counts(a) || Counts(b),
        Quantity.Product(var a, _) => Counts(a),
        Quantity.Negated(var a) => Counts(a),
        Quantity.AtLeastZero(var a) => Counts(a),
        _ => true,
    };
}
