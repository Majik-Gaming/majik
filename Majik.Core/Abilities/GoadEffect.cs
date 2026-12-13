using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 701.15, 608.2b — goad the creatures selected by this instruction.
/// The result is the set newly goaded by the resolving controller.</summary>
internal sealed record GoadEffect(DurationDef Duration) : IEffect
{
    public string Description => "Goad";

    public ValueTask ExecuteAsync(ResolutionContext context)
    {
        Apply(context, context.ChosenTargets.SelectMany(slot => slot));
        return ValueTask.CompletedTask;
    }

    internal IReadOnlyList<Permanent> Apply(ResolutionContext context, IEnumerable<object> selected,
        Player? namedPlayer = null)
    {
        if (context.Controller.Game is not { } game) return [];
        Permanent? source = null;
        if (Duration is DurationDef.Conditional && context.Source is { } permanent)
        {
            if (context.SourceIsStillThatPermanent(permanent)) source = permanent;
            else if (permanent is ManifestedCreature && context.SourceObject is { } reference)
                source = game.TryGet(reference) as Permanent;
        }
        List<Permanent>? affected = null;
        foreach (var item in selected)
            if (item is Permanent creature && game.Goad(context.Controller, creature, Duration, source, namedPlayer, context))
                (affected ??= []).Add(creature);
        return affected is null ? [] : affected;
    }

    /// <summary>Count the goaded creatures before clearing resolved goads. Static rules still apply (CR 611.3a).</summary>
    internal static IReadOnlyList<Permanent> RemoveResolved(ResolutionContext context, IEnumerable<object> selected)
    {
        if (context.Controller.Game is not { } game) return [];
        List<Permanent>? affected = null;
        HashSet<Permanent>? seen = null;
        foreach (var item in selected)
            if (item is Permanent { Zone: ZoneType.Battlefield } creature && creature.Controller?.Game == game
                && Game.Game.GoadersOf(creature) != 0 && creature.IsEffectivelyCreature()
                && (seen ??= new(ReferenceEqualityComparer.Instance)).Add(creature))
                (affected ??= []).Add(creature);
        if (affected is null) return [];
        foreach (var creature in affected) game.RemoveResolvedGoads(creature);
        return affected;
    }
}
