using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StaticPlayerFactsThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Apostle of Invasion", 2, OpponentWordings.AnOpponent, 3, "Double strike", 0)]
    [ThreeSeatCase("Bonepicker Skirge", 2, OpponentWordings.AnOpponent, 3, "Deathtouch|Lifelink", 0)]
    [ThreeSeatCase("Viridian Betrayers", 1, OpponentWordings.AnOpponent, 1, "Infect", 0)]
    [ThreeSeatCase("Zealot's Conviction", 4, OpponentWordings.AnOpponent, 3, "First strike", 1)]
    public void PoisonInTheThirdSeatCanGiveTheBonus(string name, int threshold, string keywords, int powerBonus)
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var card = (Permanent)game.Place(game.Alice, name, powerBonus == 0 ? ZoneType.Battlefield : ZoneType.Hand);
        var recipient = card;
        if (powerBonus != 0)
        {
            recipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
                auraEntry: AuraEntry.AttachedTo(recipient));
        }

        var size = Stats(recipient);
        // CR 109.5, 122.1f. Alice is the source's controller, and neither opponent meets the threshold alone yet.
        game.Alice.AddPoisonCounters(threshold);
        game.Bob.AddPoisonCounters(threshold - 1);
        game.Carol.AddPoisonCounters(threshold - 1);
        Check(false);
        game.Carol.AddPoisonCounters(1);
        Check(true);
        game.Carol.RemoveCounters(CounterType.Poison, 1);
        Check(false);

        void Check(bool enabled)
        {
            Assert.Equal((size.Power + (enabled ? powerBonus : 0), size.Toughness), Stats(recipient));
            Assert.All(keywords.Split('|'), keyword => Assert.Equal(enabled, recipient.HasEffectiveKeyword(keyword)));
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Guul Draz Vampire", 1, OpponentWordings.AnOpponent, 1, 1, true)]
    [ThreeSeatCase("Ruthless Cullblade", 1, OpponentWordings.AnOpponent, 2, 1, false)]
    public void TheThirdSeatsLifeCanGiveTheBonus(string name, int power, int toughness, bool intimidate)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)game.Place(game.Alice, name);
        game.Alice.SetLifeTotal(10);
        game.Bob.SetLifeTotal(11);
        game.Carol.SetLifeTotal(11);
        Assert.Equal((power, toughness), Stats(card));
        Assert.False(card.HasEffectiveKeyword("Intimidate"));
        game.Carol.LoseLife(1);
        Assert.Equal((power + 2, toughness + 1), Stats(card));
        Assert.Equal(intimidate, card.HasEffectiveKeyword("Intimidate"));
        game.Carol.SetLifeTotal(11);
        Assert.Equal((power, toughness), Stats(card));
        Assert.False(card.HasEffectiveKeyword("Intimidate"));
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    [ThreeSeatProof("Guul Draz Specter", 2, OpponentWordings.AnOpponent)]
    public void TheThirdSeatsEmptyHandCanGiveTheBonus()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, "Island", ZoneType.Hand);
        var last = game.Place(game.Carol, "Mountain", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Alice, "Guul Draz Specter");
        Assert.Equal((2, 2), Stats(card));
        game.Services.Zones.MoveCard(last, ZoneType.Hand, ZoneType.Graveyard, game.Carol);
        Assert.Equal((5, 5), Stats(card));
        game.Place(game.Carol, "Swamp", ZoneType.Hand);
        Assert.Equal((2, 2), Stats(card));
    }

    private static (int Power, int Toughness) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());
}
