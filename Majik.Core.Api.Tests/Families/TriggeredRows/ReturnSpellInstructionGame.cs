using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnSpellInstructionGame : TriggerInstructionGame
{
    internal const string Instruction = "return target spell or permanent to its owner's hand";
    private readonly ConditionalWeakTable<TestGame, Permanent[]> _targets = new();

    internal override string Id => "return-spell";
    internal override IReadOnlyList<string> Words => [Instruction];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // Some events occur only as a step advances with an empty stack (CR 117.4).
        // The other branch of the same slot is covered with spells waiting under the flash cast.
        var foe = Opponents(game, you)[^1];
        var targets = Enumerable.Range(0, 8).Select(_ => (Permanent)game.Place(foe, "Forest")).ToArray();
        foreach (var target in targets) game.Script(you).QueueTargets([target]);
        _targets.Add(game, targets);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => times =>
    {
        Assert.True(_targets.TryGetValue(game, out var targets));
        Assert.All(targets.Take(times), target => Assert.Contains(target, target.Owner!.Zones.Hand.GetCards()));
        Assert.All(targets.Skip(times), target => Assert.Equal(ZoneType.Battlefield, target.Zone));
    };
}
