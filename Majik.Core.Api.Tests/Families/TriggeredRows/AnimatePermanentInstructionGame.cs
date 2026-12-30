using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AnimatePermanentInstructionGame : TriggerInstructionGame
{
    internal override string Id => "animate-permanent";
    internal override IReadOnlyList<string> Words =>
        ["target land you control becomes a 3/3 Elemental creature with haste until end of turn. It's still a land",
            "target land becomes a 3/3 creature until end of turn. It's still a land"];

    private readonly ConditionalWeakTable<TestGame, Permanent> _targets = [];

    // The games know the instruction by its first sentence; the second says nothing more is lost (CR 205.1b).
    private static InstructionGame Instruction(string words) => new(words[..words.IndexOf('.')]);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = Instruction(words).PutTarget(game, you, 0);
        _targets.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _targets.TryGetValue(game, out var target);
        return Instruction(words).Watch(game, you, source, target);
    }
}
