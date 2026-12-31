using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("NotAGuard", "plays the raid cohort's printed rules in games")]
public sealed class RaidAndAttackReleaseRulesTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AleshaUsesHerPowerOnAnnouncementAndResolution(int seats, bool remove)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var alesha = (Permanent)game.Place(you, "Alesha, Who Laughs at Fate");
        var legal = game.Place(you, "Centaur Courser", ZoneType.Graveyard);
        var tooBig = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        alesha.ClearSummoningSickness();
        game.SetTurn(you);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (alesha, game.Players[^1]));
        await CounterAbilityGame.PutPending(game, you);
        await game.ResolveAsync();
        Assert.Equal(3, alesha.GetEffectivePower());
        var script = game.Script(you);
        script.OtherTargets = request =>
        {
            Assert.Contains(legal, request.LegalCandidates);
            Assert.DoesNotContain(tooBig, request.LegalCandidates);
            return [legal];
        };
        script.QueuePriorityAt(StepStateType.End, _ =>
        {
            // CR 608.2b, 608.2h: recheck the threshold, using last known information if Alesha left.
            if (remove) ScenarioKit.Leave(game, alesha);
            else CountersService.Remove(alesha, CounterType.PlusOnePlusOne);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(remove ? ZoneType.Battlefield : ZoneType.Graveyard, legal.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WarshriekerUsesTheStackAndItsManaEmptiesAtThePhaseBoundary(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.SetTurn(you);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (attacker, game.Players[^1]));
        game.SetTurn(you, StepStateType.PostCombatMain);
        await ScenarioKit.Cast(game, you, "Mardu Warshrieker", "CCCR");
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.PutPending(game, you);

        // CR 605.1b, 106.4: a creature entering cannot create a triggered mana ability.
        Assert.Single(game.Services.Stack.TargetableOnStack());
        Assert.Equal(0, you.ManaPool.Counts.Total);
        await game.ResolveAsync();
        var mana = you.ManaPool.Counts;
        Assert.Equal((1, 1, 1, 3), (mana.Red, mana.White, mana.Black, mana.Total));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(0, you.ManaPool.Counts.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RigHaulerAsksWhetherToReturnItsTargetOnlyOnResolution(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var victim = game.Place(foe, "Hill Giant");
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.SetTurn(you);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (attacker, foe));
        game.SetTurn(you, StepStateType.PostCombatMain);
        await ScenarioKit.Cast(game, you, "Deadeye Rig-Hauler", "CCCU");
        await CounterAbilityGame.ResolveTop(game);
        var script = game.Script(you);
        script.QueueTargets([victim]);
        await CounterAbilityGame.PutPending(game, you);

        // CR 603.3d, 603.5: the target is chosen before the optional effect resolves.
        Assert.Single(script.TargetRequestsSeen);
        Assert.Single(game.Services.Stack.TargetableOnStack());
        script.QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MeriaCanTapAnArtifactCreatureThatEnteredThisTurnForMana(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var meria = (Permanent)game.Place(you, "Meria, Scholar of Antiquity");
        var artifact = (Permanent)await game.EnterAsync(you, "Ornithopter");
        var mana = Assert.Single(Payment.AbilitiesOf(meria, game.Services.Effects));
        game.Script(you).QueueFromBattlefield(artifact);

        // CR 302.6, 605.1a: Meria's cost taps another object and the mana ability resolves immediately.
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(meria, mana)));
        Assert.True(artifact.IsTapped);
        Assert.Equal(1, you.ManaPool.Counts.Green);
        Assert.Empty(game.Services.Stack.TargetableOnStack());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task GutterDwellerOnlyExilesAfterSacrificingAnotherCreature(int seats, bool sacrifice)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var dweller = (Permanent)game.Place(you, "Redcap Gutter-Dweller");
        var top = (Card)you.Zones.Library.CardsView[0];
        var fodder = sacrifice ? game.Place(you, "Grizzly Bears") : null;
        if (fodder is not null)
        {
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueFromBattlefield(fodder);
        }
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(sacrifice ? 1 : 0, dweller.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(sacrifice ? ZoneType.Exile : ZoneType.Library, top.Zone);
        if (fodder is not null)
        {
            Assert.Equal(ZoneType.Graveyard, fodder.Zone);
            Assert.Same(you, top.RuntimeExileCastAllowedCaster);
            await game.BeginStepAsync(StepStateType.Cleanup);
            Assert.Null(top.RuntimeExileCastAllowedCaster);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HunterUsesOneActivationEachOwnTurnAndKeepsTheCardForTheNextTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        var hunter = (Permanent)game.Place(you, "Snowslope Hunter");
        var paid = game.Place(you, "Mind Stone");
        var spare = game.Place(you, "Hill Giant");
        game.Place(foe, "Mind Stone");
        var top = (Card)you.Zones.Library.CardsView[0];
        var activation = Assert.Single(hunter.Abilities.OfType<IActivatedAbility>());
        game.SetTurn(you);
        game.Script(you).QueueChoice(options => [options.Single(option => ReferenceEquals(option, paid))]);
        Assert.True(await game.ActivateAsync(you, activation));
        await game.ResolveAsync();
        Assert.False(await game.ActivateAsync(you, activation));
        Assert.Equal(ZoneType.Battlefield, spare.Zone);

        using (game.Game.EnterScope()) hunter.ChangeController(foe);
        Assert.False(await game.ActivateAsync(foe, activation));
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        var turn = 2;
        foreach (var opponent in game.Players.Skip(1)) await game.RunTurnAsync(opponent, turn++);
        var availableAtEnd = false;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            availableAtEnd = top.RuntimeExileCastAllowedCaster == you;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, turn);
        Assert.True(availableAtEnd);
        Assert.Null(top.RuntimeExileCastAllowedCaster);
    }

    [Theory]
    [InlineData(2, "declared")]
    [InlineData(4, "declared")]
    [InlineData(2, "entered attacking")]
    [InlineData(4, "entered attacking")]
    [InlineData(2, "previous turn")]
    [InlineData(4, "previous turn")]
    [InlineData(2, "opponent")]
    [InlineData(4, "opponent")]
    [InlineData(2, "opponent this turn")]
    [InlineData(4, "opponent this turn")]
    public async Task RaidCountsOnlyYourDeclarationsThisTurn(int seats, string history)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var attackerSeat = history.StartsWith("opponent", StringComparison.Ordinal) ? game.Bob : you;
        var attackedSeat = attackerSeat == you ? game.Players[^1] : you;
        game.SetTurn(attackerSeat);
        var attacker = (Permanent)game.Place(attackerSeat, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        // CR 508.4, 508.6: only declaration counts, even after that attacker is gone.
        if (history == "entered attacking")
        {
            using var scope = game.Game.EnterScope();
            game.Game.BeginCombat(you).PutAttacking(attacker, AttackTarget.Player(attackedSeat));
        }
        else
            await DefendingPlayerDamageInAGameTests.Declare(game, attackerSeat, (attacker, attackedSeat));
        ScenarioKit.Leave(game, attacker);
        var followingTurn = history is "previous turn" or "opponent";
        if (followingTurn) await game.RunTurnAsync(you, turn: 2);
        game.SetTurn(history == "opponent this turn" ? attackerSeat : you, StepStateType.PostCombatMain, turn: followingTurn ? 2 : 1);
        var draws = game.Record<CardDrawnEvent>();

        if (history == "opponent this turn") await game.EnterAsync(you, "Storm Fleet Spy");
        else await ScenarioKit.Cast(game, you, "Storm Fleet Spy", "CCU");
        await game.ResolveAsync();

        Assert.Equal(history == "declared" ? 1 : 0, draws.Count(draw => draw.Player == you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryRaidCreatureNeedsAnAttackToTrigger(int seats)
    {
        const string cohort = "Majik.Core.Api.Tests/Definitions/released-cards/raid-and-attack-triggers.txt";
        var names = Ratchet.Rows(Ratchet.Working.Read(cohort)).Select(row => row[0]).Where(name =>
            EmbeddedCardRepository.Shared.GetByName(name)!.OracleText?.Contains("When this creature enters, if you attacked this turn, ", StringComparison.Ordinal) == true).ToArray();
        Assert.NotEmpty(names);
        foreach (var name in names)
        foreach (var attacked in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            game.SetTurn(you);
            var attacker = (Permanent)game.Place(you, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            if (attacked) await DefendingPlayerDamageInAGameTests.Declare(game, you, (attacker, game.Players[^1]));
            var source = game.Place(you, name, ZoneType.Hand);
            var pending = game.Services.Triggers.PendingCount;

            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);

            Assert.Equal(attacked ? 1 : 0, game.Services.Triggers.QueuedSince(pending).Count(firing => firing.Source == source));
        }
    }

    [Theory]
    [InlineData(2, "Gorehorn Raider", "CCCCR")]
    [InlineData(4, "Mardu Heart-Piercer", "CCCR")]
    [InlineData(2, "Storm Fleet Pyromancer", "CCCCR")]
    [InlineData(4, "Gorehorn Raider", "CCCCR")]
    [InlineData(2, "Mardu Heart-Piercer", "CCCR")]
    [InlineData(4, "Storm Fleet Pyromancer", "CCCCR")]
    public async Task RaidDamageStillUsesTheCreatureThatLeft(int seats, string name, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(you);
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (attacker, foe));
        game.SetTurn(you, StepStateType.PostCombatMain);
        var life = foe.LifeTotal;
        var source = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        game.Script(you).QueueTargets([foe]);
        Assert.True(await game.CastAsync(you, source));
        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        await CounterAbilityGame.PutPending(game, you);
        Assert.Single(game.Services.Stack.TargetableOnStack());
        ScenarioKit.Leave(game, source);
        await game.ResolveAsync();

        // CR 113.7a: the trigger still deals damage after its source leaves.
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(life - 2, foe.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScaleguardChecksForACounterAtTheDeclaration(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(you);
        game.Place(you, "Elite Scaleguard");
        var marked = (Permanent)game.Place(you, "Grizzly Bears");
        var tooLate = (Permanent)game.Place(you, "Hill Giant");
        marked.ClearSummoningSickness();
        tooLate.ClearSummoningSickness();
        var chosen = (Permanent)game.Place(foe, "Ornithopter");
        var untouched = (Permanent)game.Place(foe, "Memnite");
        CountersService.Add(marked, CounterType.PlusOnePlusOne);
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (marked, foe), (tooLate, foe));
        CountersService.Add(tooLate, CounterType.PlusOnePlusOne);
        game.Script(you).QueueTargets([chosen]);
        await CounterAbilityGame.PutPending(game, you);

        // CR 508.2a: a counter added after the declaration cannot create another attack trigger.
        Assert.Single(game.Services.Stack.TargetableOnStack());
        await game.ResolveAsync();
        Assert.True(chosen.IsTapped);
        Assert.False(untouched.IsTapped);
    }
}
