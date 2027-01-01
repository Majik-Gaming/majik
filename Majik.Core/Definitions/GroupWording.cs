namespace Majik.Core.Definitions;

/// <summary>The printed order of a damaged group and its players, where it isn't the usual "each [group] and each
/// player". Who is hit is the same: the wording only says how the line is printed back (CR 120.1).</summary>
public enum GroupWording
{
    /// <summary>"each [group] (and each player / each opponent)".</summary>
    Usual,

    /// <summary>"each creature with flying your opponents control": the controller after the keyword.</summary>
    ControllerLast,

    /// <summary>"each opponent and each creature they control".</summary>
    OpponentsFirstTheyControl,

    /// <summary>"each opponent and each creature your opponents control".</summary>
    OpponentsFirst,

    /// <summary>"each opponent and 1 damage to each creature your opponents control": the same number said twice.</summary>
    OpponentsFirstRepeated,
}
