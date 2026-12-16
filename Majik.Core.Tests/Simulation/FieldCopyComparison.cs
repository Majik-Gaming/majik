using System.Collections;
using System.Reflection;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

internal static class FieldCopyComparison
{
    internal static void Check(FieldInfo field, object live, object copy, Func<Player, Player> playerFor, SimServices? services = null)
    {
        var expected = field.GetValue(live);
        var actual = field.GetValue(copy);
        var name = CopyFields.Name(field);
        switch (field.GetCustomAttribute<NotCopiedAttribute>()?.Rule)
        {
            case CopyRule.Transient:
                var empty = field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null;
                Assert.True(Equals(empty, expected) && Equals(empty, actual), $"{name}: transient value must be empty.");
                break;
            case CopyRule.LiveOnly:
                Assert.True(actual is null, $"{name}: only the live game should have listeners.");
                break;
            case CopyRule.ItsOwn:
                if (name == "Permanent.ActiveEffects" && live is Permanent { Zone: not ZoneType.Battlefield })
                    Assert.True(actual is null, $"{name}: an off-battlefield copy has no layer service.");
                else
                {
                    Assert.True(expected is not null && actual is not null && !ReferenceEquals(expected, actual),
                        $"{name}: the copy must have its own value.");
                    if (expected is BattlefieldRegistrations)
                    {
                        var source = (Card)live;
                        var target = (Card)copy;
                        Assert.True(source.BattlefieldRegistrationCount > 0
                            && target.BattlefieldRegistrationCount == source.BattlefieldRegistrationCount
                            && target.ActiveBattlefieldRegistrations == source.ActiveBattlefieldRegistrations,
                            $"{name}: the copy must rebuild each registration and its active state.");
                    }
                }
                break;
            case CopyRule.Remade:
                var rule = field.GetCustomAttribute<NotCopiedAttribute>()!;
                var reader = CopyFields.Reader(field, rule);
                Assert.True(reader is not null, $"{name}: ReadBy must name a property.");
                Assert.True(actual is null, $"{name}: the copy must rebuild the value on read.");
                var rebuilt = reader!.GetValue(copy);
                var original = reader.GetValue(live);
                Assert.True(original is not null && rebuilt is not null && !ReferenceEquals(original, rebuilt),
                    $"{name}: {rule.ReadBy} must read the original and the rebuilt value.");
                // The Saga getter can synthesize a tracker from its source without
                // storing it. The four read-only views are caches of their readers.
                if (rebuilt is not Majik.Core.CardData.Sagas.SagaState)
                    Assert.True(ReferenceEquals(expected, original) && ReferenceEquals(rebuilt, field.GetValue(copy)),
                        $"{name}: {rule.ReadBy} must read and populate this field.");
                Equal(original, rebuilt, playerFor, name, services);
                break;
            default:
                Assert.True(expected is not null, $"{name}: the live specimen needs a value.");
                Equal(expected, actual, playerFor, name, services);
                break;
        }
    }

    private static void Equal(object? expected, object? actual, Func<Player, Player> playerFor, string path, SimServices? services)
    {
        var mismatch = Difference(expected, actual, playerFor, path, new(ReferenceEqualityComparer.Instance), services);
        Assert.True(mismatch is null, mismatch);
    }

    private static string? Difference(object? expected, object? actual, Func<Player, Player> playerFor, string path,
        Dictionary<object, object> seen, SimServices? services)
    {
        if (expected is null || actual is null)
            return expected is null && actual is null ? null : $"{path}: value missing on one side.";
        if (expected is Player player)
            return ReferenceEquals(actual, playerFor(player)) ? null : $"{path}: expected the copy's seat for {player.Name}.";
        if (expected is Card card)
            return actual is Card other && card.InstanceId == other.InstanceId && !ReferenceEquals(card, other)
                ? null : $"{path}: expected the copy of {card.PrintedName}.";
        var type = expected.GetType();
        if (services is not null && SimServices.Maps(type))
            return ReferenceEquals(actual, services.Map(expected)) ? null : $"{path}: expected the copy's service.";
        // The player's cost reductions share their immutable definition.
        // Their delegates are still compared, including any captured values.
        var isReduction = expected is SpellCostReductionAbility;
        if (SimRebinder.IsLeaf(type))
            return Equals(expected, actual) ? null : $"{path}: expected {expected}, got {actual}.";
        if (expected is Delegate a)
        {
            if (actual is not Delegate b || a.Method != b.Method) return $"{path}: delegate method changed.";
            return Difference(a.Target, b.Target, playerFor, path + ".Target", seen, services);
        }

        // Empty collections and immutable values may be shared. A populated
        // mutable collection or state object must belong to the copy.
        if (ReferenceEquals(expected, actual) && expected is not IEnumerable && !isReduction)
            return $"{path}: shared {type.Name}.";
        if (!type.IsValueType && seen.TryGetValue(expected, out var prior) && ReferenceEquals(prior, actual))
            return null;
        seen[expected] = actual;

        if (expected is CounterCollection counters && actual is CounterCollection copiedCounters)
        {
            foreach (var (kind, count) in counters.All)
                if (copiedCounters.Count(kind) != count || counters.Since(kind) != copiedCounters.Since(kind))
                    return $"{path}: {kind} count or stamp changed.";
            return counters.All.Count == copiedCounters.All.Count ? null : $"{path}: counter kinds changed.";
        }
        if (expected is ZoneManager zones && actual is ZoneManager copiedZones)
        {
            foreach (var zone in Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None))
            {
                var difference = Difference(zones.GetZone(zone), copiedZones.GetZone(zone), playerFor, $"{path}.{zone}", seen, services);
                if (difference is not null) return difference;
            }
            return null;
        }
        if (expected is IZone sourceZone && actual is IZone targetZone)
        {
            if (sourceZone.Type != targetZone.Type) return $"{path}: zone changed.";
            return Difference(sourceZone.GetCards(), targetZone.GetCards(), playerFor, path + ".Cards", seen, services);
        }
        if (expected is IEnumerable sequence && actual is IEnumerable otherSequence)
        {
            var left = sequence.Cast<object?>().ToList();
            var right = otherSequence.Cast<object?>().ToList();
            if (left.Count != right.Count) return $"{path}: expected {left.Count} entries, got {right.Count}.";
            if (left.Count != 0 && ReferenceEquals(expected, actual)) return $"{path}: shared collection.";

            var unordered = expected is IDictionary ||
                type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISet<>));
            for (var i = 0; i < left.Count; i++)
            {
                var itemPath = $"{path}[{i}]";
                if (unordered)
                {
                    var match = right.FindIndex(value => Difference(left[i], value, playerFor, itemPath, new(seen, seen.Comparer), services) is null);
                    if (match < 0) return $"{itemPath}: no matching set or dictionary entry.";
                    right.RemoveAt(match);
                }
                else if (Difference(left[i], right[i], playerFor, itemPath, seen, services) is { } mismatch)
                    return mismatch;
            }
            return null;
        }

        if (actual.GetType() != type) return $"{path}: expected {type.Name}, got {actual.GetType().Name}.";
        for (var c = type; c is not null && c != typeof(object); c = c.BaseType)
        foreach (var member in c.GetFields(CopyFields.Declared))
        {
            var difference = Difference(member.GetValue(expected), member.GetValue(actual), playerFor,
                $"{path}.{CopyFields.MemberName(member)}", seen, services);
            if (difference is not null) return difference;
        }
        return null;
    }
}
