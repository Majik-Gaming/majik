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
    private sealed class Witness
    {
        internal bool Resolved;
        internal BoardSpellGame.Board Board = null!;
    }

    private readonly PerGame<Witness> _damage = new();
    internal override string Id => "prevent-combat-damage";
    internal override IReadOnlyList<string> Words => [InteractionInstructionGame.Fog];
    internal override bool IsControllerOnlyInstruction(string words) =>
        !words.Contains("target ", StringComparison.Ordinal) && !words.Contains("this creature", StringComparison.Ordinal)
        && !words.Contains("other creatures", StringComparison.Ordinal) && !words.Contains(" by it ", StringComparison.Ordinal)
        && !words.Contains(" to it ", StringComparison.Ordinal);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == InteractionInstructionGame.Fog) return;
        var witness = new Witness();
        witness.Board = PreventCombatDamageSpellGame.ArrangeDamage(game, [you], Opponents(game, you)[0], words,
            source, () => witness.Resolved);
        _damage[game] = witness;
        witness.Board.QueueTargets(game.Script(you));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == InteractionInstructionGame.Fog) return times => InteractionInstructionGame.Prevented(game, you, times);
        var witness = _damage[game];
        return times =>
        {
            witness.Resolved = times > 0;
            witness.Board.Then().GetAwaiter().GetResult();
            Assert.Equal(witness.Board.ExpectedResult(), witness.Board.Observe());
        };
    }
}
