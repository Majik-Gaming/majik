using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"destroy target ..." (CR 701.8, 603.3d, 608.2b). The permanents to choose are of the side no head watches, so
/// that one destroyed is no new event of a head; an artifact is no creature, so words about a controller use artifacts.</summary>
internal sealed class DestroyTargetInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    private readonly Dictionary<TestGame, Permanent[]> _victims = [];

    internal override string Id => "destroy-target";

    internal override IReadOnlyList<string> Words =>
    [
        "destroy target creature", "destroy target artifact", "destroy up to one target artifact",
        "destroy another target artifact", "destroy target artifact an opponent controls", "you may destroy target creature",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = Victims(game, you, head, words);

    /// <summary>What the words may name, each queued as the choice of one trigger.</summary>
    internal static Permanent[] Victims(TestGame game, Player you, string head, string words)
    {
        // "an opponent controls" in the head is the only side watched beside yours; the victims take the other one.
        var owner = words.EndsWith("opponent controls", StringComparison.Ordinal)
            || !head.Contains("an opponent controls", StringComparison.Ordinal)
            ? game.Players.First(seat => seat != you) : you;
        var victims = Enumerable.Range(0, Spares).Select(_ => words.Contains("creature", StringComparison.Ordinal)
            ? TriggerEventGame.Creature(game, owner) : Trinket(game, owner)).ToArray();
        foreach (var victim in victims) game.Script(you).QueueTargets([victim]);
        return victims;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        // The source stays where its event left it: on the battlefield, or in the graveyard after its own death.
        var stays = source.Zone;
        return times =>
        {
            Destroyed(victims, times);
            Assert.Equal(stays, source.Zone);
        };
    }

    internal static void Destroyed(IReadOnlyList<Permanent> victims, int times)
    {
        Assert.All(victims.Take(times), victim => Assert.Equal(ZoneType.Graveyard, victim.Zone));
        Assert.All(victims.Skip(times), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
    }

    internal static Permanent Trinket(TestGame game, Player owner) => (Permanent)game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Artifact("Fixture Trinket", "").Build(), owner));
}
