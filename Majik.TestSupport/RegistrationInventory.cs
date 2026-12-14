using System.Collections;
using System.Reflection;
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
        [.. Effects(services), .. Replacements(services), .. Handlers(services)];

    /// <summary>Continuous effects in order, each with its timestamp (CR 613.7).</summary>
    public static IEnumerable<string> Effects(GameServices services) =>
        services.Effects.RegisteredEffects
            .Where(e => !e.HasEnded())
            .Select(e => $"effect {e.GetType().Name} {e.Source?.InstanceId} @{e.CreatedAt.Order}");

    public static IEnumerable<string> Replacements(GameServices services) =>
        services.Replacements.All
            .Where(r => !services.Wiring.Contains(r))
            .Select(r => $"replacement {r.GetType().Name} {Bound(r)}");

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
