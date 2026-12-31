using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageShieldInstructionGame : TriggerInstructionGame
{
    private readonly ConditionalWeakTable<TestGame, object> _chosen = [];

    internal override string Id => DamageShieldWords.Row;
    internal override IReadOnlyList<string> Words =>
        [DamageShieldWords.Example, "prevent the next 1 damage that would be dealt to you this turn"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (DamageShieldWords.Read(words)?.Arrange(game, you) is not { } target) return;
        _chosen.AddOrUpdate(game, target);
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        _chosen.TryGetValue(game, out var target);
        return DamageShieldWords.Read(words)!.Watch(game, you, source, target);
    }
}
