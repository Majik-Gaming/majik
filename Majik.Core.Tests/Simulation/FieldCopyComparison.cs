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
    internal static void Check(FieldInfo field, object live, object copy, Func<Player, Player> playerFor,
        ClonedGame? state = null, SimServices? services = null)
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
                Equal(original, rebuilt, playerFor, name, state, services);
                break;
            default:
                Assert.True(expected is not null, $"{name}: the live specimen needs a value.");
                Equal(expected, actual, playerFor, name, state, services);
                break;
        }
    }

    private static void Equal(object? expected, object? actual, Func<Player, Player> playerFor, string path,
        ClonedGame? state, SimServices? services)
    {
        var mismatch = Difference(expected, actual, playerFor, path, new(ReferenceEqualityComparer.Instance), state, services);
        Assert.True(mismatch is null, mismatch);
    }

    /// <summary>Whether the comparison cannot tell these two values of one game apart.</summary>
    internal static bool Same(object first, object second) => ReferenceEquals(first, second)
        || Difference(first, second, player => player, "", new(ReferenceEqualityComparer.Instance), null, null) is null;

    private static string? Difference(object? expected, object? actual, Func<Player, Player> playerFor, string path,
        Dictionary<object, object> seen, ClonedGame? state, SimServices? services)
    {
        if (expected is null || actual is null)
            return expected is null && actual is null ? null : $"{path}: value missing on one side.";
        if (expected is Player player)
            return ReferenceEquals(actual, playerFor(player)) ? null : $"{path}: expected the copy's seat for {player.Name}.";
        if (expected is Card card)
            return actual is Card other && card.InstanceId == other.InstanceId && !ReferenceEquals(card, other)
                && (state is null || !state.CardMap.TryGetValue(card.InstanceId, out var mapped) || ReferenceEquals(other, mapped))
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
            return Difference(a.Target, b.Target, playerFor, path + ".Target", seen, state, services);
        }

        // Empty collections and immutable values may be shared. A populated
        // mutable collection or state object must belong to the copy.
        if (ReferenceEquals(expected, actual) && expected is not IEnumerable && !isReduction)
            return $"{path}: shared {type.Name}.";
        if (!type.IsValueType && seen.TryGetValue(expected, out var prior) && ReferenceEquals(prior, actual))
            return null;
        seen[expected] = actual;

        if (expected is ZoneManager zones && actual is ZoneManager copiedZones)
        {
            foreach (var zone in Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None))
            {
                var difference = Difference(zones.GetZone(zone), copiedZones.GetZone(zone), playerFor, $"{path}.{zone}", seen, state, services);
                if (difference is not null) return difference;
            }
            return null;
        }
        if (expected is IZone sourceZone && actual is IZone targetZone)
        {
            if (sourceZone.Type != targetZone.Type) return $"{path}: zone changed.";
            return Difference(sourceZone.GetCards(), targetZone.GetCards(), playerFor, path + ".Cards", seen, state, services);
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
                    var match = right.FindIndex(value => Difference(left[i], value, playerFor, itemPath, new(seen, seen.Comparer), state, services) is null);
                    if (match < 0) return $"{itemPath}: no matching set or dictionary entry.";
                    right.RemoveAt(match);
                }
                else if (Difference(left[i], right[i], playerFor, itemPath, seen, state, services) is { } mismatch)
                    return mismatch;
            }
            return null;
        }

        if (actual.GetType() != type) return $"{path}: expected {type.Name}, got {actual.GetType().Name}.";
        // The sweep fills each member of a state object it knows, and SimRebinder carries every
        // member of an object it copies. Nothing vouches for one copied in a third way.
        if (state is not null && !type.IsValueType && !ReferenceEquals(expected, actual) && type.Namespace?.StartsWith("Majik.", StringComparison.Ordinal) == true
            && !CopyFields.OtherHolders.Contains(type) && !CopyFields.IsOnlyItsConstructor(type)
            && !ReferenceEquals(state.Rebinder.Held(expected), actual))
            return $"{path}: {type.Name} is copied by hand. Add it to CopyFields.CopiedByHand so that each of its fields is checked.";
        for (var c = type; c is not null && c != typeof(object); c = c.BaseType)
        foreach (var member in c.GetFields(CopyFields.Declared))
        {
            if (member.IsDefined(typeof(NotCopiedAttribute), false)) continue;
            var difference = Difference(member.GetValue(expected), member.GetValue(actual), playerFor,
                $"{path}.{CopyFields.MemberName(member)}", seen, state, services);
            if (difference is not null) return difference;
        }
        return null;
    }
}
