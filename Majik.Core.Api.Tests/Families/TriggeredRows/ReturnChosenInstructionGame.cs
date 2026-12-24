using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return a creature you control to its owner's hand" (CR 608.2d): the controller chooses as it resolves. The
/// victims are picked among other permanents of yours the words also name, which stay. No words name a creature: one
/// returned would be a new event of the departure heads. Printed creature lines are played by their cards.</summary>
internal sealed class ReturnChosenInstructionGame : TriggerInstructionGame
{
    private const int Spares = 4;

    private readonly Dictionary<TestGame, Permanent[]> _victims = [];

    internal override string Id => "return-chosen";

    internal override IReadOnlyList<string> Words =>
    [
        "return an artifact you control to its owner's hand", "return another artifact you control to its owner's hand",
        "you may return an artifact you control to its owner's hand",
        "return another permanent you control to its owner's hand",
        "return two artifacts you control to their owner's hand",
        "return up to two artifacts you control to their owner's hand",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var creature = words.Contains("creature", StringComparison.Ordinal);
        var victims = Enumerable.Range(0, Spares * Number(words)).Select(_ => creature
            ? TriggerEventGame.Creature(game, you) : DestroyTargetInstructionGame.Trinket(game, you)).ToArray();
        foreach (var victim in victims) game.Script(you).QueueFromBattlefield(victim);
        _victims[game] = victims;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var stays = source.Zone;
        return times =>
        {
            var returned = times * Number(words);
            Assert.All(victims.Take(returned), victim => Assert.Contains(victim, victim.Owner!.Zones.Hand.GetCards()));
            Assert.All(victims.Skip(returned), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
            Assert.Equal(stays, source.Zone);
        };
    }
}
