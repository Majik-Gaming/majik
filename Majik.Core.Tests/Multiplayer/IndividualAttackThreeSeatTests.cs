using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class IndividualAttackThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Campaign of Vengeance", 1, OpponentWordings.DefendingPlayer)]
    public async Task EachAttackerDrainsItsOwnDefendingPlayer()
    {
        using var game = new TestGame(new(Deck: ["Wastes", "Wastes"]), carol: new());
        game.Place(game.Alice, "Campaign of Vengeance");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
    }
    [Theory]
    [ThreeSeatCase("Leeching Sliver", 1, OpponentWordings.DefendingPlayer, CardSubtype.Sliver, false)]
    [ThreeSeatCase("Sanctum Seeker", 1, OpponentWordings.EachOpponent, CardSubtype.Vampire, true)]
    [ThreeSeatCase("Tenured Inkcaster", 2, OpponentWordings.EachOpponent, CardSubtype.Bear, true)]
    public async Task LifeLossFollowsThePrintedPlayers(string card, CardSubtype type, bool allOpponents)
    {
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        game.Place(game.Alice, card);
        var matching = Creature(game, game.Alice, type);
        if (card == "Tenured Inkcaster") matching.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var other = Creature(game, game.Alice, CardSubtype.Elf);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(matching, game.Carol), new(other, game.Bob)]));
        var beforeDamage = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(allOpponents ? 21 : 20, game.Alice.LifeTotal);
            Assert.Equal(allOpponents ? 19 : 20, game.Bob.LifeTotal);
            Assert.Equal(19, game.Carol.LifeTotal);
            beforeDamage = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(beforeDamage);
    }

    [Theory]
    [ThreeSeatCase("Calculating Lich", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Gahiji, Honored One", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Genestealer Locus", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Skyboon Evangelist", 3, OpponentWordings.AnOpponent)]
    public async Task AnOpponentCanBeTheThirdSeat(string card)
    {
        using var game = new TestGame(bob: new(Deck: ["Forest"]), carol: new());
        game.Place(game.Alice, card);
        var attackingOpponent = Creature(game, game.Bob, CardSubtype.Bear);
        var attackingController = Creature(game, game.Bob, CardSubtype.Bear);
        attackingOpponent.Counters.Add(CounterType.Charge, 1);
        attackingController.Counters.Add(CounterType.Charge, 1);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attackingOpponent, game.Carol), new(attackingController, game.Alice)]));
        var beforeDamage = false;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(20, game.Alice.LifeTotal);
            Assert.Equal(20, game.Bob.LifeTotal);
            Assert.Equal(card == "Calculating Lich" ? 19 : 20, game.Carol.LifeTotal);
            Assert.Equal(card == "Gahiji, Honored One" ? 4 : 2, attackingOpponent.GetEffectivePower());
            Assert.Equal(card == "Genestealer Locus" ? 5 : 4, attackingOpponent.GetEffectiveToughness());
            Assert.Equal(4, attackingController.GetEffectiveToughness());
            Assert.Equal(card == "Skyboon Evangelist", attackingOpponent.HasEffectiveKeyword("Flying"));
            Assert.False(attackingController.HasEffectiveKeyword("Flying"));
            beforeDamage = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob);
        Assert.True(beforeDamage);
    }

    [Fact]
    [ThreeSeatProof("Ojutai, Soul of Winter", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheDragonOffersATargetAndCanChooseTheThirdSeatsPermanent()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), carol: new());
        var ojutai = (Permanent)game.Place(game.Alice, "Ojutai, Soul of Winter");
        var dragon = Creature(game, game.Alice, CardSubtype.Dragon);
        var other = Creature(game, game.Alice, CardSubtype.Bear);
        var secondSeatsCreature = Creature(game, game.Bob, CardSubtype.Bear);
        var thirdSeatsCreature = Creature(game, game.Carol, CardSubtype.Bear);
        var choices = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            choices++;
            Assert.Equivalent(new[] { secondSeatsCreature, thirdSeatsCreature }, request.LegalCandidates, strict: true);
            return [thirdSeatsCreature];
        };
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, game.Bob), new(other, game.Carol)]));
        var checkedInCombat = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(thirdSeatsCreature.IsTapped);
            Assert.True(UntapStepRestrictions.ShouldSkipUntap(thirdSeatsCreature, game.Carol));
            Assert.False(secondSeatsCreature.IsTapped);
            Assert.False(ojutai.IsTapped);
            checkedInCombat = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(1, choices);
        Assert.True(checkedInCombat);
    }

    private static Permanent Creature(TestGame game, Player owner, CardSubtype type)
    {
        var definition = CardDefinition.Creature("Fixture Witness", "", 2, 4).WithSubtype(type).Build();
        return game.Place(owner, (Permanent)DefinitionBuild.Build(definition, owner));
    }

}
