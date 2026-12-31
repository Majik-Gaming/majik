using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 115.3, 601.2c, 601.2f. A price applies once when a target matches,
/// or scales with the number of distinct targets beyond the specified allowance. It is part of the locked total, so a cast
/// that doesn't pay its mana cost still pays an increase (CR 118.9d). <see cref="Game.Casting.TargetPricedCost"/> says which
/// targets can be paid.</summary>
public sealed record CostTargetPrice(TargetSpec? Predicate = null, int? Beyond = null, bool SourceOnly = false, bool Strive = false)
{
    internal int Multiplier(ICard spell, ICard source, Player you)
    {
        if (spell is not Card { PendingCastTargets: { } slots }) return 0;
        if (Beyond is { } free) return Math.Max(0, Different(slots) - free);

        foreach (var slot in slots)
            foreach (var target in slot)
                if (Matches(target, source, you)) return 1;
        return 0;
    }

    /// <summary>How many objects and players <paramref name="slots"/> name, each once (CR 115.3).</summary>
    internal static int Different(IReadOnlyList<IReadOnlyList<object>> slots)
    {
        if (slots.Count == 1) return slots[0].Count;
        HashSet<object> distinct = new(ReferenceEqualityComparer.Instance);
        HashSet<Guid>? entries = null;
        foreach (var slot in slots)
            foreach (var target in slot)
                if (target is StackEntry entry) (entries ??= []).Add(entry.EntryId);
                else distinct.Add(target);
        return distinct.Count + (entries?.Count ?? 0);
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
