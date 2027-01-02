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
    private const string NamedLand = "that player returns a land they control to its owner's hand";
    private const string NamedCreature = "that player returns a creature they control to its owner's hand";

    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "return-chosen";

    internal override IReadOnlyList<string> Words =>
    [
        "return an artifact you control to its owner's hand", "return another artifact you control to its owner's hand",
        "you may return an artifact you control to its owner's hand",
        "return another permanent you control to its owner's hand",
        "return two artifacts you control to their owner's hand",
        "return up to two artifacts you control to their owner's hand",
        "return three creatures you control to their owner's hand",
        NamedLand, NamedCreature,
    ];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) => words switch
    {
        NamedLand when at is YourCastEventGame => ["Whenever a player casts a spell"],
        NamedCreature when at is EachStepEventGame => [EachStepEventGame.EachPlayersUpkeep],
        NamedLand or NamedCreature => [],
        _ => base.HeadsFor(at, words),
    };

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words is NamedLand or NamedCreature)
        {
            var chooser = game.Players.Last(player => player != you);
            var noun = words == NamedLand ? "Forest" : "Grizzly Bears";
            game.Place(you, noun);
            var returned = Enumerable.Range(0, Spares).Select(_ => (Permanent)game.Place(chooser, noun)).ToArray();
            foreach (var card in returned) game.Script(chooser).QueueChoice(options =>
                [Assert.Single(options, option => ReferenceEquals(option, card))]);
            _victims[game] = returned;
            return;
        }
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
