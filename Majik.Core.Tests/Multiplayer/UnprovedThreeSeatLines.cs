using Majik.Core.CardData;
using Majik.TestSupport;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// What the three-seat table (<see cref="ThreeSeatTable"/>) has not proved yet.
/// <para><see cref="EachOpponent"/>: every "each opponent" line without a
/// proof, each naming the OPEN issue that says why not. One entry per line
/// (<c>Card|Line</c>), sorted ordinally, so parallel edits merge. The guard
/// fails on an unproved line that is not listed and on a listed line that is
/// now proved: the list only shrinks.</para>
/// <para><see cref="TargetOpponent"/>, <see cref="EachPlayer"/> and
/// <see cref="AnOpponent"/>: the same for "target opponent" (#4813), "each
/// player" (#4814) and "an opponent" (#4815).</para>
/// <para>For "defending player", whose proofs wait for multi-defender combat
/// (#4816, #4781), no list is kept: the number of unproved rows of the table only falls
/// against main's (<c>ThreeSeatTableTests.TheUnprovedCount_OnlyFalls</c>,
/// #4869), so a new card that names opponents arrives with its proof. #4700
/// added, once, the lines of cards that arrived with the Legacy and Vintage
/// pool and are refused.</para>
/// </summary>
public static class UnprovedThreeSeatLines
{
    /// <summary>The lists, one file for all wordings (#5828): wording, card,
    /// line, issue.</summary>
    public const string List = "Majik.Core.Tests/Multiplayer/unproved-three-seat-lines.tsv";

    private static readonly IReadOnlyList<string[]> Rows = ExceptionList.OfLists(
        ExceptionList.Rows(List, columns: 4, keyColumns: 3),
        nameof(OpponentWordings.EachOpponent), nameof(OpponentWordings.TargetOpponent),
        nameof(OpponentWordings.EachPlayer), nameof(OpponentWordings.AnOpponent));

    public static readonly IReadOnlyDictionary<string, int> EachOpponent = Of(OpponentWordings.EachOpponent);
    public static readonly IReadOnlyDictionary<string, int> TargetOpponent = Of(OpponentWordings.TargetOpponent);
    public static readonly IReadOnlyDictionary<string, int> EachPlayer = Of(OpponentWordings.EachPlayer);
    public static readonly IReadOnlyDictionary<string, int> AnOpponent = Of(OpponentWordings.AnOpponent);

    private static IReadOnlyDictionary<string, int> Of(OpponentWordings wording) =>
        Rows.Where(r => r[0] == wording.ToString())
            .ToDictionary(r => $"{r[1]}|{r[2]}", r => ExceptionList.Number(r[3]), StringComparer.Ordinal);

    /// <summary>The wordings that keep a list, with the list.</summary>
    public static readonly IReadOnlyDictionary<OpponentWordings, IReadOnlyDictionary<string, int>> Listed =
        new Dictionary<OpponentWordings, IReadOnlyDictionary<string, int>>
        {
            [OpponentWordings.EachOpponent] = EachOpponent,
            [OpponentWordings.TargetOpponent] = TargetOpponent,
            [OpponentWordings.EachPlayer] = EachPlayer,
            [OpponentWordings.AnOpponent] = AnOpponent,
        };
}
