using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GoadGroupInstructionWitness
{
    private const string Count = "for each creature goaded this way";
    private const string Clear = "investigate for each goaded creature you control. Then each creature you control is no longer goaded";
    private readonly PerGame<Permanent[]> _targets = new();

    internal static bool Reads(string words) => words == Clear || words.EndsWith(Count, StringComparison.Ordinal);

    internal void Arrange(TestGame game, Player you, string words)
    {
        var foe = game.Players.Last(seat => seat != you);
        Permanent Creature(Player seat, int power) => game.Place(seat, new Creature("Goad fixture", "", power, 4));
        if (words == Clear)
        {
            var yourCreature = Creature(you, 2);
            var theirCreature = Creature(foe, 2);
            _targets[game] = [yourCreature, theirCreature];
            game.Game.Goad(foe, yourCreature, DurationDef.Indefinite);
            game.Game.Goad(you, theirCreature, DurationDef.Indefinite);
            return;
        }

        var old = Creature(foe, 5);
        game.Game.Goad(you, old, DurationDef.Indefinite);
        var mine = Creature(foe, 2);
        var theirs = Creature(foe, 3);
        ((Permanent)game.Place(you, "Holy Strength")).AttachTo(mine);
        ((Permanent)game.Place(you, "Holy Strength")).AttachTo(old);
        ((Permanent)game.Place(foe, "Holy Strength")).AttachTo(theirs);
        _targets[game] = [old, mine, theirs];
    }

    internal Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var targets = _targets[game];
        var multiplier = 1 << you.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season");
        if (words == Clear)
        {
            var clues = Clues();
            return times =>
            {
                Assert.Equal(clues + times * multiplier, Clues());
                Assert.Equal(times == 0, game.Game.IsGoadedBy(targets[1].Controller!, targets[0]));
                Assert.True(game.Game.IsGoadedBy(you, targets[1]));
            };
        }
        var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
        var fresh = targets[1];
        return times =>
        {
            Assert.Equal(times > 0, game.Game.IsGoadedBy(you, fresh));
            Assert.True(game.Game.IsGoadedBy(you, targets[0]));
            Assert.False(game.Game.IsGoadedBy(you, targets[2]));
            if (source.IsPresentOnBattlefield)
                Assert.Equal(counters + (times > 0 ? multiplier : 0), source.Counters.Count(CounterType.PlusOnePlusOne));
        };

        int Clues() => you.Zones.Battlefield.CardsView.Count(card => card.Name == "Clue Token");
    }
}
