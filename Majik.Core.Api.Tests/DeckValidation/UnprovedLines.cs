using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// Per-line exceptions for the deck validation tables (#4334): every printed
/// line that no test proves yet, each naming the OPEN issue that will prove it.
/// The entries are <c>unproved-lines.tsv</c> (#5828), one line each: two PRs
/// that touch different lines are merged by row, without hand work. A deck is validated when this list holds none of its
/// lines. There is no count to keep in step; the guard derives the gap from the
/// generated table (see <see cref="DeckValidationTableTests"/>).
///
/// <para>Key: <c>Deck|Card|Line</c> (the deck as in the table file name, the
/// card's name, the line number). Value: the issue number. The guard fails on
/// an unproved line that is not listed, on a listed line that is now proved
/// (remove the entry in the PR that proves it; the list only shrinks), on a
/// malformed key, and on an issue number that is not positive (the list's own
/// reader fails on a key out of order).
/// Whether the issue is still open is checked online only, when
/// <c>MAJIK_CHECK_DECK_VALIDATION_ISSUES=1</c> (needs <c>gh</c>): there is no
/// cheap offline way to know.</para>
/// </summary>
public static class UnprovedLines
{
    public const string List = "Majik.Core.Api.Tests/DeckValidation/unproved-lines.tsv";

    public static readonly IReadOnlyDictionary<string, int> Entries =
        ExceptionList.Rows(List, columns: 4, keyColumns: 3)
            .ToDictionary(r => $"{r[0]}|{r[1]}|{r[2]}", r => ExceptionList.Number(r[3]), StringComparer.Ordinal);
}
