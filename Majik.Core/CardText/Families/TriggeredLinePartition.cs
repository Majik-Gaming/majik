using System.Collections.Immutable;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A typed shape with its own proof partition in the triggered whole-line family.</summary>
internal abstract class TriggeredLinePartition : ITriggeredPartition
{
    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;
    internal virtual bool RequiresCreature => false;

    /// <summary>The same for one frame, for a partition whose frames differ.</summary>
    internal virtual bool RequiresCreatureFor(TriggeredAbilityDef frame) => RequiresCreature;
    internal virtual IReadOnlyList<string> Wordings => [];

    /// <summary>The ids records cite for the frames of this partition, and the one of <paramref name="frame"/>.</summary>
    internal virtual IEnumerable<string> Citations => [Id];
    internal virtual string CitationOf(TriggeredAbilityDef frame) => Id;

    // Reserve the shape even when its particular frame has no proof. It cannot fall through to a broader proof.
    internal abstract bool Owns(TriggeredAbilityDef frame);
    internal abstract bool Accepts(TriggeredAbilityDef frame);

    internal static ImmutableArray<TriggeredLinePartition> All { get; } = Discover<TriggeredLinePartition>();

    internal static TriggeredLinePartition? OwnerOf(TriggeredAbilityDef frame)
    {
        TriggeredLinePartition? owner = null;
        foreach (var partition in All)
        {
            if (!partition.Owns(frame)) continue;
            if (owner is not null)
                throw new InvalidOperationException($"Trigger partitions '{owner.Id}' and '{partition.Id}' own the same frame.");
            owner = partition;
        }
        return owner;
    }

    internal static ImmutableArray<T> Discover<T>() where T : class, ITriggeredPartition
    {
        var found = typeof(T).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(T).IsAssignableFrom(type))
            .Select(type => (T)Activator.CreateInstance(type, nonPublic: true)!)
            .OrderBy(partition => partition.Id, StringComparer.Ordinal)
            .ToImmutableArray();
        if (found.Select(partition => partition.Id).Distinct(StringComparer.Ordinal).Count() != found.Length)
            throw new InvalidOperationException($"Duplicate trigger partition IDs in {typeof(T).Name}.");
        return found;
    }
}

internal interface ITriggeredPartition
{
    string Id { get; }
}
