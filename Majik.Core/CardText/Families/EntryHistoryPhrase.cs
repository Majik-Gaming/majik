using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 400.7, 608.2h: the entry qualifies the current permanent, including after a change of controller.</summary>
internal static class EntryHistoryPhrase
{
    internal const string ShortRelativeClause = "that entered this turn";
    internal const string LongRelativeClause = "that entered the battlefield this turn";
    internal static readonly ObjectFilter.EnteredThisTurn Short = new();
    internal static readonly ObjectFilter.EnteredThisTurn Long = new(SpellsOutBattlefield: true);

    internal static ObjectFilter.EnteredThisTurn? Read(string text) => text switch
    {
        ShortRelativeClause => Short,
        LongRelativeClause => Long,
        _ => null,
    };

    internal static string Write(ObjectFilter.EnteredThisTurn entry) =>
        entry.SpellsOutBattlefield ? LongRelativeClause : ShortRelativeClause;

    internal static bool HasRelativeClause(string words) =>
        words.EndsWith(" " + ShortRelativeClause, StringComparison.Ordinal)
        || words.EndsWith(" " + LongRelativeClause, StringComparison.Ordinal);

    internal static bool EndsSentence(string words) =>
        words.EndsWith(" " + ShortRelativeClause + ".", StringComparison.Ordinal)
        || words.EndsWith(" " + LongRelativeClause + ".", StringComparison.Ordinal);
}
