using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.TestSupport;

/// <summary>
/// What a game has registered in the stores a copy carries (#5822), one line
/// each, naming its type and the cards and players it is bound to by id. Two
/// games with equal lists have the same standing registrations.
/// </summary>
public static class RegistrationInventory
{
    public static IReadOnlyList<string> Of(GameServices services) =>
        [.. Effects(services), .. Replacements(services), .. Handlers(services), .. Triggers(services), .. Registries(services)];

    /// <summary>The triggered abilities in force, one line each, and what suppresses them
    /// (CR 603.2). Delayed abilities are not standing registrations (#5533).</summary>
    public static IEnumerable<string> Triggers(GameServices services) =>
        services.Triggers.Registered
            .Where(a => a is not (DelayedTriggeredAbility or TriggeredManaAbility { ExpiresAtCleanup: true }))
            .Select(a => $"trigger {a.GetType().Name} {a.Condition.GetType().Name} {Bound(a)}")
            .Append($"trigger suppressions {services.Triggers.SourceSuppressionCount} "
                + $"{services.Triggers.CreatureEtbTriggerSuppressionCount}")
            .Order(StringComparer.Ordinal);

    /// <summary>The per-game rule registries (#5824): one line per entry, named
    /// by its store and list.</summary>
    public static IEnumerable<string> Registries(GameServices services) =>
        RegistryLists(services.Registries).SelectMany(list => list.Entries
            // An attack requirement is kept beside its source: the wiring names the requirement.
            .Where(entry => !services.Wiring.Contains(entry is ITuple { Length: 2 } pair && pair[0] is { } first ? first : entry))
            .Select(entry => $"registry {list.Name} {Describe(entry)}"));

    /// <summary>The stores of <see cref="GameRegistries"/> that hold no entries: lookups of a game's
    /// own services, which a copy fills for itself.</summary>
    private static readonly string[] NotEntries =
        ["Agents", "Players", "Randoms", "EventBuses", "ZoneServices", "ContinuousEffects", "Triggers"];

    /// <summary>The members of the casting store that are facts of the turn (a tally, "this turn",
    /// "the next spell"), not registrations of a permanent or a resolved effect: <see cref="TurnFacts"/>.</summary>
    private static readonly string[] CastingTurnFacts =
    [
        "UncounterableControllers", "UncounterableCasts", "NextSpellUncounterable", "MaxAdditionalSpells",
        "NonartifactSpellsCastThisTurn", "NoncreatureRestrictedThisTurn", "CannotCastThisTurn", "SpellsCastThisTurn",
    ];

    /// <summary>The facts of the turn the casting store holds, one line each (CR 500.1).</summary>
    public static IEnumerable<string> TurnFacts(GameServices services) =>
        RegistryLists(services.Registries, turnFacts: true).Select(list => $"{list.Name}: {list.Entries.Count}");

    /// <summary>Every list a rule registry keeps entries in, found by
    /// reflection, so a new one is covered without being named.</summary>
    public static IEnumerable<(string Name, IReadOnlyList<object> Entries)> RegistryLists(
        GameRegistries registries, bool turnFacts = false)
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var property in typeof(GameRegistries).GetProperties(Fields))
        {
            if (NotEntries.Contains(property.Name)) continue;
            var store = property.GetValue(registries)!;
            foreach (var field in store.GetType().GetFields(Fields))
            {
                if (property.Name == "Casting" && CastingTurnFacts.Contains(field.Name.TrimStart('_')) != turnFacts) continue;
                if (property.Name != "Casting" && turnFacts) continue;
                // Not entries: a lock, a change counter, a refresh callback.
                if (field.FieldType == typeof(object) || field.FieldType.IsValueType
                    || typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                var entries = field.GetValue(store) switch
                {
                    IEnumerable many => many.Cast<object>().ToList(),
                    { } one => [one],
                    null => new List<object>(),
                };
                yield return ($"{property.Name}.{field.Name.TrimStart('_')}", entries);
            }
        }
    }

    private static string Describe(object? item) => item switch
    {
        null => "-",
        Card card => $"card:{card.InstanceId}",
        Player player => $"player:{player.Id}",
        Delegate call => $"{call.Method.DeclaringType?.Name}.{call.Method.Name}({Bound(call.Target)})",
        ITuple tuple => "(" + string.Join(" ", Enumerable.Range(0, tuple.Length).Select(i => Describe(tuple[i]))) + ")",
        string or ValueType => item.ToString()!,
        _ => $"{item.GetType().Name}[{Bound(item)}]",
    };

    /// <summary>Continuous effects in order, each with its timestamp (CR 613.7).</summary>
    public static IEnumerable<string> Effects(GameServices services) =>
        services.Effects.RegisteredEffects
            .Where(e => !e.HasEnded())
            .Select(e => $"effect {e.GetType().Name} {e.Source?.InstanceId} @{e.CreatedAt.Order}");

    public static IEnumerable<string> Replacements(GameServices services) =>
        services.Replacements.All
            .Where(r => !services.Wiring.Contains(r))
            .Select(r => $"replacement {r.GetType().Name} {Bound(r)}")
            .Concat(services.Replacements.Suppressors.Select(s => $"suppression {s.GetType().Name} {Bound(s)}"));

    public static IEnumerable<string> Handlers(GameServices services) =>
        ((EventBus)services.EventBus).TypedHandlers()
            .Where(h => !services.Wiring.Contains(h.Handler)
                && h.Handler.Method.Module.Assembly == typeof(EventBus).Assembly)
            .Select(h => $"handler {h.Event.Name} {h.Handler.Method.DeclaringType!.Name}.{h.Handler.Method.Name} "
                + Bound(h.Handler.Target))
            .OrderBy(line => line, StringComparer.Ordinal);

    /// <summary>The ids of the cards and players <paramref name="holder"/> holds
    /// in its own fields, and in those of a list or closure one level down.</summary>
    private static string Bound(object? holder)
    {
        if (holder is null) return "static";
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        Collect(holder, ids, 1);
        return string.Join(",", ids);
    }

    private static void Collect(object holder, SortedSet<string> ids, int depth)
    {
        for (var type = holder.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            switch (field.GetValue(holder))
            {
                case Card card: ids.Add($"card:{card.InstanceId}"); break;
                case Player player: ids.Add($"player:{player.Id}"); break;
                case IEnumerable many when depth > 0 && many is not string:
                    foreach (var item in many)
                        if (item is Card each) ids.Add($"card:{each.InstanceId}");
                    break;
                case { } nested when depth > 0 && nested.GetType().Name.StartsWith("<>", StringComparison.Ordinal):
                    Collect(nested, ids, depth - 1);
                    break;
            }
        }
    }
}
