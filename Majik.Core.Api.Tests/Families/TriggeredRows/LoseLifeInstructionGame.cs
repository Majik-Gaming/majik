using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LoseLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lose-life";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words.StartsWith("that player loses", StringComparison.Ordinal) || words.StartsWith("they lose", StringComparison.Ordinal)
            ? at.NoNamedPlayer(head) : null;

    internal override IReadOnlyList<string> Words => ["each opponent loses 1 life", "you lose 2 life", "that player loses 1 life",
        "they lose 2 life", "target player loses 2 life", "target opponent loses 3 life", "each player loses 3 life"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!new InstructionGame(words).TargetsPlayer) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
    }

    // "That player" is the drawer or the player hit, the last opponent in both events (CR 603.2).
    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var instruction = new InstructionGame(words);
        var named = instruction.TargetsPlayer || words.StartsWith("that player", StringComparison.Ordinal)
            || words.StartsWith("they", StringComparison.Ordinal) ? InstructionGame.Opponent(game, you) : null;
        return instruction.Watch(game, you, source, named);
    }
}
