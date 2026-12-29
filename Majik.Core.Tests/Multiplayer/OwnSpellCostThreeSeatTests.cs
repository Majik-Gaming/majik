using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OwnSpellCostThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Avatar of Fury", 1, OpponentWordings.AnOpponent, "{6}{R}{R}", "{R}{R}", "RR")]
    [ThreeSeatCase("Avatar of Will", 1, OpponentWordings.AnOpponent, "{6}{U}{U}", "{U}{U}", "UU")]
    [ThreeSeatCase("Oakhame Adversary", 1, OpponentWordings.AnOpponent, "{3}{G}", "{1}{G}", "1G")]
    public async Task EitherOpponentCanChangeThePrice(string name, string full, string reduced, string mana)
    {
        foreach (var qualifyLastSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var opponent = qualifyLastSeat ? game.Carol : game.Bob;
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            var handCards = game.Players.Skip(1).Select(player => game.Place(player, "Island", ZoneType.Hand)).ToArray();

            Assert.Equal(full, Price());
            switch (name)
            {
                case "Avatar of Fury":
                    for (var i = 0; i < 7; i++) game.Place(opponent, "Forest");
                    break;
                case "Avatar of Will":
                    game.Services.Zones.MoveCard(handCards[qualifyLastSeat ? 1 : 0], ZoneType.Hand, ZoneType.Graveyard, opponent);
                    break;
                case "Oakhame Adversary":
                    game.Place(opponent, "Grizzly Bears");
                    break;
            }

            Assert.Equal(reduced, Price());
            game.AddMana(game.Alice, mana);
            Assert.True(await game.CastAsync(game.Alice, spell));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, spell.Zone);

            string Price() => CostReduction.GetEffectiveCost(spell, game.Alice, game.Players).ToBraceString();
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Academy Journeymage", 2, OpponentWordings.AnOpponent, "4U", ZoneType.Hand)]
    [ThreeSeatCase("Journey to Oblivion", 2, OpponentWordings.AnOpponent, "4W", ZoneType.Exile)]
    public async Task EntryCanMoveEitherOpponentsPermanent(string name, string mana, ZoneType destination)
    {
        foreach (var chooseLastSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var yours = game.Place(game.Alice, "Grizzly Bears");
            var chosen = game.Place(chooseLastSeat ? game.Carol : game.Bob, "Grizzly Bears");
            var other = game.Place(chooseLastSeat ? game.Bob : game.Carol, "Grizzly Bears");
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            game.Script(game.Alice).QueueTargets([chosen]);

            Assert.True(await game.CastAsync(game.Alice, spell));
            await game.ResolveAsync();

            var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
            Assert.Equal(2, offered.Count);
            Assert.Contains(chosen, offered);
            Assert.Contains(other, offered);
            Assert.Equal(destination, chosen.Zone);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
            Assert.Equal(ZoneType.Battlefield, yours.Zone);
            if (destination == ZoneType.Exile)
            {
                game.Leave(spell, ZoneType.Graveyard);
                Assert.Equal(ZoneType.Battlefield, chosen.Zone);
            }
        }
    }

    [Fact]
    [ThreeSeatProof("Delta Bloodflies", 2, OpponentWordings.EachOpponent)]
    public async Task BloodfliesDrainsBothOpponentsWhenItsControllerHasACounter()
    {
        using var game = new TestGame(new(Deck: ["Swamp", "Swamp"]), carol: new());
        var bloodflies = (Permanent)game.Place(game.Alice, "Delta Bloodflies");
        var witness = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        witness.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bloodflies, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Malakir Blood-Priest", 1, OpponentWordings.EachOpponent)]
    public async Task BloodPriestDrainsBothOpponentsForTheSameParty()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Delver of Secrets");
        var spell = game.Place(game.Alice, "Malakir Blood-Priest", ZoneType.Hand);
        game.AddMana(game.Alice, "1B");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(22, game.Alice.LifeTotal);
    }
}
