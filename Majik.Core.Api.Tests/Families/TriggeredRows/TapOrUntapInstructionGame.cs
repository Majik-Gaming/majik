using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapOrUntapInstructionGame : TriggerInstructionGame
{
    private const int Spares = 4;
    private sealed record Board(Permanent[] Victims, Permanent[] Witnesses);
    private readonly PerGame<Board> _boards = new();

    internal override string Id => "tap-or-untap";
    internal override IReadOnlyList<string> Words =>
    [
        "you may tap or untap target permanent", "you may tap or untap target creature",
        "you may tap or untap another target permanent", "you may tap or untap another target creature",
    ];

    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame && TapWordsRead.Of(TapWords(words)).Other
            ? "CR 113.7a, 601.2i: the own-cast event offers the spell on the stack and supplies no permanent for 'another'."
            : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _boards[game] = new(TapVictims.Arrange(game, you, head, TapWords(words), Spares, chooseFromLegalTargets: true),
            TapVictims.PutTypeWitnesses(game, game.Players.Last(seat => seat != you)));

    internal override void Decline(TestGame game, Player you)
    {
        for (var i = 0; i < Spares; i++)
            game.Script(you).QueueChoice(options => options.Where(option => Equals(option, "Do nothing")).ToArray());
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var script = game.Script(you);
        for (var i = 0; i < Spares; i++)
            script.QueueChoice(options => [options.FirstOrDefault(option => Equals(option, "Tap")) ?? options[0]]);
        var board = _boards[game];
        var read = TapWordsRead.Of(TapWords(words));
        return times =>
        {
            read.Check(board.Victims, times);
            foreach (var request in script.TargetRequestsSeen.Where(request => request.Effect is EffectDef.TapOrUntap))
                TapVictims.CheckTypes(read, board.Witnesses, request.LegalCandidates);
        };
    }

    private static string TapWords(string words) => "tap " + words["you may tap or untap ".Length..];
}
