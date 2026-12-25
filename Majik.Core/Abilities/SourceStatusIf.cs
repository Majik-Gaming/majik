using Majik.Core.Cards;

namespace Majik.Core.Abilities;

/// <summary>CR 603.4 — an intervening "if" about the status of the ability's own source, asked as it would trigger and again
/// as it resolves. It is about the object the firing names (<see cref="TriggeredAbility.SourceObject"/>): that object while it
/// is still there, otherwise its last known information (CR 113.7a, 608.2h). A later object of the same card is not asked
/// (CR 400.7). The conditions capture nothing, so a copied or forked ability asks about its own source.</summary>
internal static class SourceStatusIf
{
    /// <summary>"if this creature is tapped".</summary>
    public static bool Tapped(TriggeredAbility firing) => StatusOf(firing) is { IsTapped: true };

    /// <summary>"if this artifact is untapped".</summary>
    public static bool Untapped(TriggeredAbility firing) => StatusOf(firing) is { IsTapped: false };

    private static PermanentState? StatusOf(TriggeredAbility firing) =>
        firing.Source is Card source ? firing.SourceView(source).Status : null;
}
