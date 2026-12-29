using Majik.Core.Game;

namespace Majik.Core.Targeting;

/// <summary>A player dealt combat damage this turn by the source object of this announcement or resolution
/// (CR 113.7a, 400.7, 510.2, 601.2c, 608.2b). A new incarnation of the source has a separate history.</summary>
internal sealed record CombatDamagedPlayerSelector(string PrintedReference) : Selector
{
    internal const string TargetWords = "target player who was dealt combat damage by ";
    internal const string ThisTurn = " this turn";

    internal string Description => TargetWords + PrintedReference + ThisTurn;

    internal static TargetSpec Target(string printedReference)
    {
        var filter = new CombatDamagedPlayerSelector(printedReference);
        return new TargetSpec(filter, 1, 1, TargetRules.None) { Description = filter.Description };
    }

    public override IReadOnlyList<object> Select(SelectorView view) =>
        view.SourceRef is { } source && view.Viewer.Game?.Services.TurnState is TurnState turn
            ? [.. view.Game.AllPlayers.Where(player => !player.HasLost && turn.WasDealtDamageBy(player, source, combat: true))]
            : [];
}
