using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QualifiedLibrarySearchSpellGame : BoardSpellGame
{
    internal override string Row => SearchInstructionRow.Name;
    internal override string Words => "search your library for a creature card, reveal that card, put it into your hand, then shuffle";
    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("creature card", "artifact card", StringComparison.Ordinal),
        Words.Replace("then shuffle", "then shuffle and draw a card", StringComparison.Ordinal),
    ];

    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var search = new QualifiedLibrarySearchObserver(words);
        var watches = casters.GroupBy(player => player).Select(group =>
        {
            var count = group.Count();
            search.Arrange(game, group.Key, count);
            return (Observe: search.Observe(game, group.Key), Count: count);
        }).ToArray();
        return new(() => string.Join(", ", watches.Select(watch => watch.Observe(watch.Count))),
            string.Join(", ", Enumerable.Repeat("search resolved", watches.Length)));
    }
}
