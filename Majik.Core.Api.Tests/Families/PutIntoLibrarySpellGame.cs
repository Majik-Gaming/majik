using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PutIntoLibrarySpellGame : BoardSpellGame
{
    internal const string Example = "put target creature on top of its owner's library";
    internal override string Row => PutIntoLibraryRow.Partition;
    internal override string Words => Example;
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
        [Example + " tapped", "put target creature into its owner's library third from the top with a counter on it"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var move = LibraryMoveObserver.Read(words) ?? throw new InvalidOperationException(words);
        move.Stock(game, casters[0]);
        var card = move.Target(game, casters[0], foe, 0);
        var watch = move.Watch(game, [card]);
        return new(() => { watch(1); return "moved"; }, "moved") { Chosen = [card] };
    }
}
