using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MayPayTargetTests
{
    // CR 107.4e, 118.3, 603.3d, 605.3a: target first, then two hybrid pips or nothing.
    [Theory]
    [InlineData("Mountain", "Mountain", true, true)]
    [InlineData("Plains", "Plains", true, true)]
    [InlineData("Mountain", "Plains", true, true)]
    [InlineData("Mountain", "Plains", true, false)]
    [InlineData("Mountain", "Island", false, false)]
    [InlineData("Mountain", "Ancient Ziggurat", false, false)] // CR 106.6
    public async Task ShuYunTargetsBeforePaymentEvenWhenUnableToPay(string first, string second, bool asked, bool paid)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var monk = (Creature)game.Place(game.Alice, "Shu Yun, the Silent Tempest");
        var lands = new[] { (Permanent)game.Place(game.Alice, first), (Permanent)game.Place(game.Alice, second) };
        var spell = game.Place(game.Alice, "Mox Amber", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Script(game.Alice).QueueTargets([monk]);
        game.Script(game.Alice).QueueYesNo(true);
        if (!paid) game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await game.ResolveAsync();

        var decisions = log.Entries.Select(e => e.Decision).ToList();
        var target = Assert.Single(decisions.OfType<ChooseTargets>());
        var questions = decisions.OfType<YesNo>().Where(q => q.Offer is not null).ToList();
        if (asked)
        {
            var question = Assert.Single(questions);
            Assert.True(decisions.IndexOf(target) < decisions.IndexOf(question));
            Assert.Contains("{R/W}{R/W}", question.Context.Prompt);
        }
        else Assert.Empty(questions);
        Assert.All(lands, land => Assert.Equal(paid, land.IsTapped));
        Assert.Equal(paid, monk.HasEffectiveKeyword("Double strike"));
        Assert.Equal(4, monk.Power); // Prowess is independent of the payment.
    }

    // CR 603.3d: no legal creature means no ability on the stack and no offer.
    [Fact]
    public async Task EquilibriumCannotTargetTheSpellThatTriggeredIt()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Place(game.Alice, "Equilibrium");
        var land = (Permanent)game.Place(game.Alice, "Island");
        var spell = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.DoesNotContain(log.Entries, e => e.Decision is YesNo { Offer: not null });
        Assert.False(land.IsTapped);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    // CR 601.2c, 603.3d, 608.2b: choosing zero is legal. Losing every chosen target is different.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public async Task NumotOffersOnePaymentForTheRemainingLands(int chosen, int removed)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var log = new DecisionLog();
        log.Attach(game.Game);
        var numot = (Creature)game.Place(game.Alice, "Numot, the Devastator");
        var mana = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Mountain")).ToList();
        var lands = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Bob, "Forest")).ToArray();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(numot, game.Bob)]));
        script.QueueTargets(lands.Take(chosen).ToArray());
        if (removed > 0)
            script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.Leave(lands[0], ZoneType.Exile);
                return PriorityAction.Pass;
            });
        script.QueueYesNo(true);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(14, game.Bob.LifeTotal);
        var offers = log.Entries.Select(e => e.Decision).OfType<YesNo>().Where(q => q.Offer is not null);
        var resolves = chosen == 0 || removed < chosen;
        if (resolves)
        {
            var offer = Assert.Single(offers).Offer!;
            if (chosen == 0) Assert.Equal(BotIntent.None, offer.Intent);
        }
        else Assert.Empty(offers);
        Assert.All(mana, land => Assert.Equal(resolves, land.IsTapped));
        Assert.Equal(removed > 0 ? ZoneType.Exile : ZoneType.Battlefield, lands[0].Zone);
        Assert.Equal(chosen == 2 ? ZoneType.Graveyard : ZoneType.Battlefield, lands[1].Zone);
    }

    // CR 603.3d: even the attacking Goblin itself would be legal without shroud.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FrenziedGoblinHasOnlyItselfToTarget(bool shroud)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var log = new DecisionLog();
        log.Attach(game.Game);
        var goblin = (Creature)game.Place(game.Alice, "Frenzied Goblin");
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        if (shroud) ((Permanent)game.Place(game.Alice, "Lightning Greaves")).AttachTo(goblin);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(goblin, game.Bob)]));
        if (!shroud)
        {
            script.QueueTargets([goblin]);
            script.QueueYesNo(false);
        }
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(19, game.Bob.LifeTotal);
        var questions = log.Entries.Select(e => e.Decision).OfType<YesNo>();
        if (shroud) Assert.Empty(questions);
        else Assert.Equal(BotIntent.None, Assert.Single(questions).Offer!.Intent);
        Assert.False(mountain.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotValuesATapOnlyIfTheCreatureIsStillUntapped(bool tapped)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var log = new DecisionLog();
        log.Attach(game.Game);
        var squad = (Creature)game.Place(game.Alice, "Haazda Snare Squad");
        var blocker = (Creature)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Plains");
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(squad, game.Bob)]));
        script.QueueTargets([blocker]);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (tapped) blocker.Tap();
            return PriorityAction.Pass;
        });
        script.QueueYesNo(false);
        await game.RunTurnAsync(game.Alice);
        var offer = Assert.Single(log.Entries.Select(e => e.Decision).OfType<YesNo>()).Offer!;
        Assert.Equal(!tapped, PaymentOfferPolicy.ShouldPay(offer));
    }

    // CR 113.7a, 118.3, 400.7: may still pay after the attacker leaves, but it gains nothing.
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    public async Task ShieldbasherBuysIndestructibleOnlyForThisAttacker(bool mana, bool pay, bool leaves)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var log = new DecisionLog();
        log.Attach(game.Game);
        var soldier = (Creature)game.Place(game.Alice, "Estwald Shieldbasher");
        var land = mana ? (Permanent)game.Place(game.Alice, "Plains") : null;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(soldier, game.Bob)]));
        if (mana) script.QueueYesNo(pay);
        if (leaves) script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(soldier, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        bool? protectedInCombat = null;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            protectedInCombat = soldier.HasEffectiveKeyword("Indestructible");
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        var questions = log.Entries.Select(e => e.Decision).OfType<YesNo>();
        if (!mana) Assert.Empty(questions);
        else Assert.Equal(leaves, Assert.Single(questions).Offer!.Intent == BotIntent.None);
        if (!leaves) Assert.Equal(pay, protectedInCombat);
        Assert.Equal(pay, land?.IsTapped == true);
        Assert.False(soldier.HasEffectiveKeyword("Indestructible"));
    }
}
