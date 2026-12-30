using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounterStackInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<BoardSpellGame.Board> _boards = new();
    internal override string Id => "counter";
    internal override IReadOnlyList<string> Words =>
        ["counter target spell", "counter target activated ability", "counter target artifact or creature spell"];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is SelfEntryEventGame ? at.Heads : [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var board = new InteractionInstructionGame(words).Arrange(game, you)!;
        _boards[game] = board;
        board.QueueTargets(game.Script(you));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var board = _boards[game];
        return times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(board.Expected, board.Observe());
        };
    }
}

internal sealed class PreventCombatDamageInstructionGame : TriggerInstructionGame
{
    internal override string Id => "prevent-combat-damage";
    internal override IReadOnlyList<string> Words => [InteractionInstructionGame.Fog];
    internal override bool IsControllerOnlyInstruction(string words) => true;
    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        times => InteractionInstructionGame.Prevented(game, you, times);
}
