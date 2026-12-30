using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StaticControlThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Beasts of Bogardan", 2, OpponentWordings.AnOpponent, "Siege Mastodon", 1, 1, false, false)]
    [ThreeSeatCase("Kavu Runner", 1, OpponentWordings.AnOpponent, "Merfolk Looter", 0, 0, true, true)]
    [ThreeSeatCase("Night Revelers", 1, OpponentWordings.AnOpponent, "Elite Vanguard", 0, 0, true, false)]
    [ThreeSeatCase("Radiant Essence", 1, OpponentWordings.AnOpponent, "Walking Corpse", 1, 2, false, false)]
    [ThreeSeatCase("Skittish Kavu", 1, OpponentWordings.AnOpponent, "Siege Mastodon", 1, 1, false, true)]
    [ThreeSeatCase("Skyshroud Elite", 1, OpponentWordings.AnOpponent, "Irrigated Farmland", 1, 2, false, false)]
    [ThreeSeatCase("Vexing Beetle", 2, OpponentWordings.AnOpponent, "Grizzly Bears", 3, 3, false, true)]
    [ThreeSeatCase("Water Wurm", 1, OpponentWordings.AnOpponent, "Irrigated Farmland", 0, 1, false, false)]
    [ThreeSeatCase("Wu Admiral", 1, OpponentWordings.AnOpponent, "Island", 1, 1, false, false)]
    public void EitherOpponentCanChangeTheBonus(string name, string enabler, int power, int toughness, bool haste, bool negated)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var (startingPower, startingToughness) = (source.GetEffectivePower(), source.GetEffectiveToughness());
        game.Place(game.Alice, enabler);
        Expect(opponentMatches: false);

        var third = game.Place(game.Carol, enabler);
        Expect(opponentMatches: true);
        var second = (Permanent)game.Place(game.Bob, enabler);
        game.Leave(third, ZoneType.Exile);
        Expect(opponentMatches: true);
        game.Services.Effects.Register(ControlEffects.Gain(second, game.Alice));
        Expect(opponentMatches: false);

        void Expect(bool opponentMatches)
        {
            var direction = opponentMatches ? (negated ? -1 : 1) : 0;
            Assert.Equal(startingPower + direction * power, source.GetEffectivePower());
            Assert.Equal(startingToughness + direction * toughness, source.GetEffectiveToughness());
            if (haste) Assert.Equal(opponentMatches != negated, source.HasEffectiveKeyword("Haste"));
        }
    }
}
