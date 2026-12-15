using System.Collections.Immutable;

namespace Majik.Core.Simulation;

/// <summary>
/// Collects what a copy of the game could not carry, in the numbering of the game it was first
/// lost from (#6048). An earlier copy's report holds occurrences that no longer exist as objects
/// here; a copy made of it keeps them, at their own place among the ones it finds itself: each
/// one counts as a slot while the entries are walked, so an ordinal never changes as the game is
/// copied again (CR 603.3b). It allocates only when something is left out.
/// </summary>
/// <typeparam name="T">The issue: <see cref="StackCopyIssue"/> or <see cref="TriggerOccurrenceIssue"/>.</typeparam>
internal struct IssueLog<T>(ImmutableArray<T> inherited, Func<T, int> ordinalOf)
{
    private int _next;
    private ImmutableArray<T>.Builder? _issues;

    /// <summary>The place of the entry being looked at, counting what earlier copies left out.</summary>
    internal int Ordinal { get; private set; }

    /// <summary>Call before looking at the next entry: the omissions that were before it go first.</summary>
    internal void Reach()
    {
        while (!inherited.IsDefaultOrEmpty && _next < inherited.Length && ordinalOf(inherited[_next]) <= Ordinal)
        {
            (_issues ??= ImmutableArray.CreateBuilder<T>()).Add(inherited[_next++]);
            Ordinal++;
        }
    }

    /// <summary>The entry just looked at has been dealt with.</summary>
    internal void Next() => Ordinal++;

    internal void Add(T issue) => (_issues ??= ImmutableArray.CreateBuilder<T>()).Add(issue);

    /// <summary>The report: every omission after the last entry comes last.</summary>
    internal ImmutableArray<T> Finish()
    {
        while (!inherited.IsDefaultOrEmpty && _next < inherited.Length)
            (_issues ??= ImmutableArray.CreateBuilder<T>()).Add(inherited[_next++]);
        return _issues?.ToImmutable() ?? [];
    }
}
