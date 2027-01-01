using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>Counts one declaration or one direct target's partition (CR 506.5, 508.3, 508.4).</summary>
internal readonly record struct DeclaredAttackCount(int Minimum, WatchedSubject? With = null, bool Exact = false, bool Goaded = false)
{
    internal static DeclaredAttackCount Alone => new(1, Exact: true);

    internal bool Accepts(int count) => Exact ? count == Minimum : count >= Minimum;

    internal bool Includes(Permanent attacker, Permanent? source, Player you) =>
        (!Goaded || Game.Game.GoadersOf(attacker) != 0)
        && (With is not { } subject || subject.Matches(attacker, source, you, atDeclaration: true));

    // Check membership by object identity first. A required attacker is part of the cohort but cannot be its own companion.
    internal int Measure<T>(IReadOnlyList<T> group, Func<T, Permanent?> attackerOf, Permanent? source, Player you,
        ObjectRef? required, Action<T>? capture = null)
    {
        if (required is null && With is null && !Goaded && capture is null) return group.Count;

        var count = 0;
        var found = required is null;
        foreach (var item in group)
        {
            if (attackerOf(item) is not { } attacker) continue;
            if (required == attacker.Ref)
                found = true;
            else if (Includes(attacker, source, you))
                count++;
            else
                continue;
            capture?.Invoke(item);
        }
        return found ? count : -1;
    }

    internal bool TryBind(IReadOnlyList<TriggeringObject> group, Permanent? source, Player you, ObjectRef? required,
        TriggeredAbility? firing, bool collect, bool amount)
    {
        // Preserve the immutable original cohort when there is no filter. Filtered cohorts are also immutable.
        var selected = collect && (With is not null || Goaded)
            ? ImmutableArray.CreateBuilder<TriggeringObject>() : null;
        Action<TriggeringObject>? capture = selected is null ? null : selected.Add;
        var count = Measure(group, static item => item.OnTheBattlefield, source, you, required, capture);
        if (!Accepts(count)) return false;
        if (firing is null) return true;
        if (collect) firing.SetTriggeringObjects(selected is null ? group : selected.ToImmutable());
        if (amount) firing.SetTriggeringAmount(count);
        return true;
    }
}
