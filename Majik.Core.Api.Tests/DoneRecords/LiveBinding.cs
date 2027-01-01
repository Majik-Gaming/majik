using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// #6318 — a live triggered ability against the one its typed input (frame, keyword and value, printed text) builds
/// over the same bearer: the source, the player it was built for, the active zones, and everything its condition,
/// targets, effects and intervening "if" captured. A condition of the right class with another operand differs.
/// </summary>
internal static class LiveBinding
{
    private static readonly FieldInfo InterveningIf = typeof(TriggeredAbility)
        .GetField("_interveningIfFor", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly Dictionary<Type, FieldInfo[]> Fields = new();

    /// <summary>#6319 — the objects a definition's frames make, opened field by field (#6318 opened conditions and
    /// effects): every ability (a mana, activated or cost-modifying ability, the static marker), the costs they pay
    /// the riders on mana, Ward bindings, and the replacement effects the frames register. A typed spending
    /// restriction is also opened so its predicate and captured filter are checked together.</summary>
    private static readonly Type[] OpenedInstalled =
        [typeof(IAbility), typeof(ICost), typeof(ManaRider), typeof(WardEffect), typeof(IReplacementEffect),
            typeof(CreatureTypeChoice), typeof(ColorChoice), typeof(ChosenCardName), typeof(ObjectCostSelection), typeof(PermanentNoun)];

    private static bool IsInstalledObject(Type type) => Array.Exists(OpenedInstalled, opened => opened.IsAssignableFrom(type))
        // The read a mana line asks the game (CR 106.7): its source, scope and the closure that evaluates it.
        || type == typeof(PostCostManaOutput)
        || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ManaRead<>);

    internal static string? Difference(TriggeredAbility expected, TriggeredAbility live)
    {
        bool Alike(object? a, object? b) => Same(a, b, expected, live, 0);

        if (!ReferenceEquals(live.Source, expected.Source)) return "the source differs";
        if (!ReferenceEquals(live.BuiltFor, expected.BuiltFor)) return "the controller differs";
        if (!live.ActiveZones.SetEquals(expected.ActiveZones)) return "the active zone differs";
        if (!Alike(expected.Condition, live.Condition)) return "the event condition differs";
        if (live.TargetRequests.Count != expected.TargetRequests.Count) return "the target count differs";
        if (live.DamageDivision != expected.DamageDivision) return "the damage allocation differs";
        if (live.Effects.Count != expected.Effects.Count) return "the effect count differs";
        for (var i = 0; i < expected.Effects.Count; i++)
            if (!Alike(expected.Effects[i], live.Effects[i])) return "the effect differs";
        // After the effects: a request carries the same instructions (#6388), and a wrong one is named above.
        for (var i = 0; i < expected.TargetRequests.Count; i++)
            if (!Alike(expected.TargetRequests[i], live.TargetRequests[i]))
                return $"target {i + 1} expected {expected.TargetRequests[i]}, installed {live.TargetRequests[i]}";
        if (!Alike(InterveningIf.GetValue(expected), InterveningIf.GetValue(live))) return "the intervening \"if\" differs";
        return live.KeywordName == expected.KeywordName ? null : "the keyword differs";
    }

    /// <summary>Cards, players and services are the same object or they differ. What a build makes afresh (a
    /// closure, a condition, an effect, a record holding one) is the same when what it holds is.</summary>
    internal static bool Same(object? expected, object? live) => Same(expected, live, null, null, 0);

    // CR 702.178, 722.2a: compare the wrapper's gate, then the program and behaviour of its child.
    // The held trigger has live registration state that a fresh materialization does not acquire.
    internal static bool SameConditionalTriggerGrant(ConditionalSelfGrant expected, ConditionalSelfGrant live) =>
        expected.Ability is TriggeredAbility { Program: TriggerProgram.FrameProgram program } trigger
        && live.Ability is TriggeredAbility { GrantedByConditionalSelfGrant: true } installed
        && installed.Program == program && installed.CarriesOnlyItsProgram
        && Difference(trigger, installed) is null
        && FieldsOf(typeof(ConditionalSelfGrant)).All(field => field.FieldType == typeof(IAbility)
            || Same(field.GetValue(expected), field.GetValue(live)));

    /// <summary>Compare a registration with the abilities already paired by its owning line. Registrations
    /// can capture a record whose predicate leads back to the registration's own closure.</summary>
    internal static bool SameRegistration(Func<Action> expected, Func<Action> live, Dictionary<object, object> bindings) =>
        Same(expected, live, null, null, 0, bindings);

    // CR 107.4e-f: ManaCost.Equals does not compare the hybrid or Phyrexian payment symbols.
    internal static bool SameMana(ManaCost expected, ManaCost? live) => live is not null
        && expected.Equals(live) && expected.MinimumTotal == live.MinimumTotal
        && expected.HasSpendColors == live.HasSpendColors
        && expected.HybridPips.SequenceEqual(live.HybridPips)
        && expected.PhyrexianPips.SequenceEqual(live.PhyrexianPips)
        && expected.PhyrexianPartners.SequenceEqual(live.PhyrexianPartners);

    [ThreadStatic]
    private static string[]? _unread;

    /// <summary>As <see cref="Same(object?, object?)"/>, without reading the named fields of a mana ability: a
    /// factory that checks "can tap" and pays a damage cost in its own form holds them as other closures.</summary>
    internal static bool SameWithoutManaChecks(ManaAbility expected, ManaAbility live)
    {
        var previous = _unread;
        _unread = ["_canActivateCheck", "_additionalCostPayer"];
        try { return Same(expected, live, null, null, 0); }
        finally { _unread = previous; }
    }

    private static bool Same(object? expected, object? live, TriggeredAbility? built, TriggeredAbility? installed, int depth,
        Dictionary<object, object>? bindings = null)
    {
        if (expected is not null && bindings is not null && bindings.TryGetValue(expected, out var bound))
            return ReferenceEquals(bound, live);
        if (ReferenceEquals(expected, live)) return true;
        if (expected is null || live is null || expected.GetType() != live.GetType()) return false;
        // A closure may hold the ability it belongs to: each holds its own.
        if (ReferenceEquals(expected, built) && ReferenceEquals(live, installed)) return true;
        if (depth > 12) return false;
        if (bindings is null) return SameContents(expected, live, built, installed, depth, null);

        bindings.Add(expected, live);
        try { return SameContents(expected, live, built, installed, depth, bindings); }
        finally { bindings.Remove(expected); }
    }

    private static bool SameContents(object expected, object live, TriggeredAbility? built, TriggeredAbility? installed,
        int depth, Dictionary<object, object>? bindings)
    {
        if (expected is Delegate expectedCall)
        {
            var calls = expectedCall.GetInvocationList();
            var liveCalls = ((Delegate)live).GetInvocationList();
            return calls.Length == liveCalls.Length && calls.Zip(liveCalls).All(pair => pair.First.Method == pair.Second.Method
                && Same(pair.First.Target, pair.Second.Target, built, installed, depth + 1, bindings));
        }

        // CR 113.7: what a frame makes for a card is bound to that card and face, whichever context built it.
        if (expected is FrameBuildContext context)
            return ReferenceEquals(context.Card, ((FrameBuildContext)live).Card) && context.FaceOrdinal == ((FrameBuildContext)live).FaceOrdinal;
        if (expected is ManaCost mana) return SameMana(mana, (ManaCost)live);
        if (expected is CopyTypeLine typeLine && live is CopyTypeLine installedTypeLine)
            return typeLine.Types.SetEquals(installedTypeLine.Types)
                && typeLine.RetainSubtypes.SetEquals(installedTypeLine.RetainSubtypes);

        var type = expected.GetType();
        var isRecord = type.GetMethod("<Clone>$") is not null;
        if (expected.Equals(live)) return true;
        if (expected is IList list)
        {
            var other = (IList)live;
            return list.Count == other.Count && Enumerable.Range(0, list.Count)
                .All(i => Same(list[i], other[i], built, installed, depth + 1, bindings));
        }
        if (!(isRecord || type.IsNestedPrivate || expected is ITriggerCondition or IEffect || IsInstalledObject(type)
                || expected is SpendRestriction { SpellFilter: not null }
                || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)))
            return false;
        return FieldsOf(type).All(field => _unread is { } unread && field.DeclaringType == typeof(ManaAbility)
                && Array.IndexOf(unread, field.Name) >= 0
            || Same(field.GetValue(expected), field.GetValue(live), built, installed, depth + 1, bindings));
    }

    private static FieldInfo[] FieldsOf(Type type)
    {
        lock (Fields)
        {
            if (Fields.TryGetValue(type, out var fields)) return fields;
            var found = new List<FieldInfo>();
            for (var at = type; at is not null && at != typeof(object) && at != typeof(ValueType); at = at.BaseType)
                found.AddRange(at.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                        | BindingFlags.DeclaredOnly)
                    // An identity and the moment it was made say nothing about what the object does.
                    .Where(field => field.FieldType != typeof(Guid) && field.FieldType != typeof(Guid?)
                        && !(field.DeclaringType == typeof(ActivatedAbility) && field.Name == "<Timestamp>k__BackingField")));
            return Fields[type] = [.. found];
        }
    }
}
