namespace Majik.Core.Layers;

/// <summary>Which object a term of a resolving effect's duration tracks (CR 611.2b).</summary>
public enum DurationObject { Source, Affected }

/// <summary>The live state a duration requires of its tracked object.</summary>
public enum DurationState
{
    OnBattlefield,
    Tapped,
    ControlledByYou,
    PowerAtMostOther,
    ControlledByNamedPlayer,
    HasCounter,
}

public readonly record struct DurationCondition(DurationObject Object, DurationState State)
{
    public Counters.CounterType? Counter { get; init; }
}

// CR 611.2b: the period that began with this activation or firing can end
// while it waits on the stack. A new period during its own resolution counts.
internal readonly record struct DurationHistory(bool Tapped, int Untaps, int ControlChanges)
{
    // CR 707.10: "you" in a copy another player controls is that player, whose control has its own period. The count of
    // control changes as the copy was made, or -1 where that player did not control the source then.
    private int? CopyControlChanges { get; init; }

    internal static DurationHistory? Of(object? source) => source is Cards.Permanent permanent
        ? new(permanent.IsTapped, permanent.LiveState.UntapCount, permanent.LiveState.ControlChangeCount)
        : null;

    /// <summary>The history a copy starts with: the original's, but for another player's own control of the source.</summary>
    internal static DurationHistory? ForCopy(DurationHistory? original, object? source, Players.Player? from, Players.Player to) =>
        original is { } history && !ReferenceEquals(from, to) && source is Cards.Permanent permanent
            ? history with
            {
                CopyControlChanges = ReferenceEquals(permanent.Controller, to) ? permanent.LiveState.ControlChangeCount : -1,
            }
            : original;

    internal bool Allows(DurationDef.Conditional duration, DurationHistory atResolution, DurationHistory now)
    {
        bool continuous = true;
        foreach (var term in duration.Conditions)
        {
            if (term.Object != DurationObject.Source) continue;
            switch (term.State)
            {
                case DurationState.Tapped:
                    if (!atResolution.Tapped || atResolution.Untaps != now.Untaps) return true;
                    continuous &= Tapped && Untaps == now.Untaps;
                    break;
                case DurationState.ControlledByYou:
                case DurationState.ControlledByNamedPlayer:
                    if (atResolution.ControlChanges != now.ControlChanges) return true;
                    var since = term.State == DurationState.ControlledByYou ? CopyControlChanges ?? ControlChanges : ControlChanges;
                    // A period that begins after the copy was made has not ended before the live check below.
                    continuous &= since == -1 || since == now.ControlChanges;
                    break;
            }
        }
        // The live terms must also hold when the service registers the effect.
        return continuous;
    }
}
