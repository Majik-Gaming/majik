using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 115.3, 601.2c, 601.2f. A price applies once when a target matches,
/// or scales with the number of distinct targets beyond the specified allowance.</summary>
public sealed record CostTargetPrice(TargetSpec? Predicate = null, int? Beyond = null, bool SourceOnly = false, bool Strive = false)
{
    internal int Multiplier(ICard spell, ICard source, Player you)
    {
        if (spell is not Card { PendingCastTargets: { } slots }) return 0;
        if (Beyond is { } free)
        {
            if (slots.Count == 1) return Math.Max(0, slots[0].Count - free);
            HashSet<object> distinct = new(ReferenceEqualityComparer.Instance);
            HashSet<Guid>? entries = null;
            foreach (var slot in slots)
                foreach (var target in slot)
                    if (target is StackEntry entry) (entries ??= []).Add(entry.EntryId);
                    else distinct.Add(target);
            return Math.Max(0, distinct.Count + (entries?.Count ?? 0) - free);
        }

        foreach (var slot in slots)
            foreach (var target in slot)
                if (Matches(target, source, you)) return 1;
        return 0;
    }

    internal bool Matches(object target, ICard source, Player you)
    {
        if (SourceOnly) return ReferenceEquals(target, source);
        return Predicate?.Filter switch
        {
            ZoneSelector zone when target is Card card && card.Zone == zone.Zone
                => LiveDefinition.Matches(zone.Filter, new LiveScope(source as Permanent, you, you.Game?.Services.Effects), card),
            SpellSelector spells => spells.Matches(target is StackEntry entry ? entry.Object : target, you, null),
            _ => false,
        };
    }
}
