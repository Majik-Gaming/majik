using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RegenerationInstructionGame : TriggerInstructionGame
{
    internal override string Id => "regenerate";
    internal override IReadOnlyList<string> Words =>
        ["regenerate this creature", "regenerate it", "regenerate target creature", "regenerate each creature you control"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => words switch
    {
        "regenerate this creature" => at.CannotChangeSource,
        "regenerate it" => at.CannotChangeSource
            ?? (at.ItNamesSourceFor(head) ? null : "CR 603.2: the event must name the source as 'it'."),
        _ => null,
    };

    private readonly ConditionalWeakTable<TestGame, Permanent> _targets = [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var instruction = new InstructionGame(words);
        if (instruction.PermanentTarget is null) return;
        var target = instruction.PutTarget(game, you, 0);
        _targets.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _targets.TryGetValue(game, out var target);
        return new InstructionGame(words).Watch(game, you, source, target);
    }
}
