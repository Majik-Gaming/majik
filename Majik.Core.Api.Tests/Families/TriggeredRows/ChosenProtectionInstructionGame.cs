using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ChosenProtectionInstructionGame : TriggerInstructionGame
{
    internal override string Id => "chosen-protection";
    internal override IReadOnlyList<string> Words =>
        ["target creature you control gains protection from the color of your choice until end of turn"];

    private readonly ConditionalWeakTable<TestGame, Permanent> _targets = [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var instruction = new InstructionGame(words);
        var target = instruction.PutTarget(game, you, 0);
        _targets.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
        InstructionGame.QueueColor(game, you);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _targets.TryGetValue(game, out var target);
        return new InstructionGame(words).Watch(game, you, source, target);
    }
}
