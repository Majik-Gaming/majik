using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapGroupInstructionGame : TriggerInstructionGame
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, Permanent[]> _board = [];
    internal override string Id => TapGroupSpellGame.Partition;
    internal override IReadOnlyList<string> Words =>
        ["tap all creatures your opponents control", "tap all artifacts", "tap all lands target player controls"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var name = words switch
        {
            "tap all artifacts" => "Sol Ring",
            "tap all lands target player controls" => "Forest",
            _ => "Grizzly Bears",
        };
        _board.Add(game, [.. game.Players.Select(p => (Permanent)game.Place(p, name))]);
        if (!TapGroupBoard.Aims(words)) return;

        var target = Opponents(game, you)[0];
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(target, request.LegalCandidates);
            return [target];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = Opponents(game, you)[0];
        var board = _board.GetValue(game, _ => throw new InvalidOperationException("Tap board was not arranged."))
            .Select(p => (Card: p, StartedTapped: p.IsTapped,
            Affected: TapGroupBoard.Picks(words, p, source, you, target))).ToArray();
        return times =>
        {
            foreach (var (card, tapped, affected) in board)
                Assert.Equal(tapped || times > 0 && affected, card.IsTapped);
        };
    }
}
