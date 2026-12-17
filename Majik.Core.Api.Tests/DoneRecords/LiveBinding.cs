using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;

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

    internal static string? Difference(TriggeredAbility expected, TriggeredAbility live)
    {
        bool Alike(object? a, object? b) => Same(a, b, expected, live, 0);

        if (!ReferenceEquals(live.Source, expected.Source)) return "the source differs";
        if (!ReferenceEquals(live.BuiltFor, expected.BuiltFor)) return "the controller differs";
        if (!live.ActiveZones.SetEquals(expected.ActiveZones)) return "the active zone differs";
        if (!Alike(expected.Condition, live.Condition)) return "the event condition differs";
        if (live.TargetRequests.Count != expected.TargetRequests.Count) return "the target count differs";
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

    private static bool Same(object? expected, object? live, TriggeredAbility? built, TriggeredAbility? installed, int depth)
    {
        if (ReferenceEquals(expected, live)) return true;
        if (expected is null || live is null || expected.GetType() != live.GetType()) return false;
        // A closure may hold the ability it belongs to: each holds its own.
        if (ReferenceEquals(expected, built) && ReferenceEquals(live, installed)) return true;
        if (depth > 12) return false;
        if (expected is Delegate expectedCall)
        {
            var calls = expectedCall.GetInvocationList();
            var liveCalls = ((Delegate)live).GetInvocationList();
            return calls.Length == liveCalls.Length && calls.Zip(liveCalls).All(pair => pair.First.Method == pair.Second.Method
                && Same(pair.First.Target, pair.Second.Target, built, installed, depth + 1));
        }

        var type = expected.GetType();
        var isRecord = type.GetMethod("<Clone>$") is not null;
        if (expected.Equals(live)) return true;
        if (expected is IList list)
        {
            var other = (IList)live;
            return list.Count == other.Count && Enumerable.Range(0, list.Count)
                .All(i => Same(list[i], other[i], built, installed, depth + 1));
        }
        if (!(isRecord || type.IsNestedPrivate || expected is ITriggerCondition or IEffect
                || type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)))
            return false;
        return FieldsOf(type).All(field =>
            Same(field.GetValue(expected), field.GetValue(live), built, installed, depth + 1));
    }

    private static FieldInfo[] FieldsOf(Type type)
    {
        lock (Fields)
        {
            if (Fields.TryGetValue(type, out var fields)) return fields;
            var found = new List<FieldInfo>();
            for (var at = type; at is not null && at != typeof(object) && at != typeof(ValueType); at = at.BaseType)
                found.AddRange(at.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                    | BindingFlags.DeclaredOnly));
            return Fields[type] = [.. found];
        }
    }
}
