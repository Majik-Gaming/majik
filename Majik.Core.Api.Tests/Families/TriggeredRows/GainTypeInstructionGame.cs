using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainTypeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "gain-type";
    internal override IReadOnlyList<string> Words =>
        ["target permanent becomes an artifact in addition to its other types until end of turn"];

    private readonly ConditionalWeakTable<TestGame, Permanent> _targets = [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = new InstructionGame(words).PutTarget(game, you, 0);
        _targets.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _targets.TryGetValue(game, out var target);
        return new InstructionGame(words).Watch(game, you, source, target);
    }
}
