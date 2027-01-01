using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return target ... to its owner's hand" (CR 400.3, 603.3d, 608.2b). Words about your own permanents take victims
/// of yours; the others take the side <see cref="DestroyTargetInstructionGame.Victims"/> picks.</summary>
internal sealed class ReturnTargetInstructionGame : TriggerInstructionGame
{
    private const int Spares = 4;

    private readonly PerGame<Permanent[]> _victims = new();

    private const string ReturnIt = ReturnFromGraveyardInstructionGame.ReturnIt;

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words != ReturnIt ? base.HeadsFor(at, words)
            : at is WatchedDamageEventGame ? at.Heads.Where(WatchedDamageEventGame.NamesCreature) : [];

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        var named = at is SelfBecomesTargetEventGame && words.Contains("return that ", StringComparison.Ordinal);
        if (words != ReturnIt && !named) return Watch(game, you, source, words);
        var creature = named ? SelfBecomesTargetEventGame.Named(game, source)
            : WatchedDamageEventGame.NamedCreature(game, source);
        var sourceZone = source.Zone;
        return times =>
        {
            Assert.Equal(times > 0 ? ZoneType.Hand : ZoneType.Battlefield, creature.Zone);
            if (times > 0) Assert.Contains(creature, creature.Owner!.Zones.Hand.GetCards());
            Assert.Equal(sourceZone, source.Zone);
        };
    }

    internal override string Id => "return-target";

    internal override IReadOnlyList<string> Words =>
    [
        ReturnIt, "return target creature to its owner's hand", "return target artifact to its owner's hand",
        "return up to one target artifact to its owner's hand", "return another target artifact to its owner's hand",
        "return target artifact an opponent controls to its owner's hand",
        "return another target artifact you control to its owner's hand",
        "return up to one other target artifact you control to its owner's hand",
        "you may return target creature to its owner's hand",
        "return two target creatures to their owners' hands", "you may return up to two target creatures to their owners' hands",
        "return two target lands you control to their owner's hand",
        "return up to two other target artifacts and/or creatures to their owners' hands",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // "return that permanent" chooses nothing.
        if (words == ReturnIt || words.Contains("return that ", StringComparison.Ordinal)) return;
        if (!words.Contains(" you control", StringComparison.Ordinal))
        {
            _victims[game] = DestroyTargetInstructionGame.Victims(game, you, head, words);
            return;
        }

        var picks = DestroyTargetInstructionGame.Picks(words);
        var victims = Enumerable.Range(0, Spares * picks).Select(_ => words.Contains(" lands ", StringComparison.Ordinal)
            ? (Permanent)game.Place(you, "Forest") : DestroyTargetInstructionGame.Trinket(game, you)).ToArray();
        foreach (var chosen in victims.Chunk(picks)) game.Script(you).QueueTargets([.. chosen]);
        _victims[game] = victims;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var stays = source.Zone;
        return times =>
        {
            var returned = times * DestroyTargetInstructionGame.Picks(words);
            Assert.All(victims.Take(returned), victim => Assert.Contains(victim, victim.Owner!.Zones.Hand.GetCards()));
            Assert.All(victims.Skip(returned), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
            Assert.Equal(stays, source.Zone);
        };
    }
}
