using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttachedHitReturnInAGameTests
{
    private const string Sword = "Sword of Light and Shadow";

    [Theory]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life " + AttachedHitLifeReturnEffectGame.Return, true)]
    [InlineData("Whenever enchanted creature deals combat damage to a player", "you gain 7 life " + AttachedHitLifeReturnEffectGame.Return, false)]
    [InlineData("Whenever this creature attacks", "you gain 7 life " + AttachedHitLifeReturnEffectGame.Return, false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life and you may return target creature card from your graveyard to your hand", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life and you may return up to one target artifact card from your graveyard to your hand", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life and return up to one target creature card from your graveyard to your hand", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you may return up to one target creature card from your graveyard to your hand", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life and you may return up to two target creature cards from your graveyard to your hand", false)]
    [InlineData("Whenever equipped creature deals combat damage to a player", "you gain 7 life and you may return up to one target creature card from your graveyard to the battlefield", false)]
    public void TheJoinedReadingIsLimitedToItsProvedEventAndInstructions(string head, string words, bool allowed)
    {
        var frame = TriggerProductGame.TryFrame(head, words);
        Assert.Equal(allowed, frame is not null && TriggerProductGame.Allowed(frame));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheJoinedProductPlaysWithItsOwnEventAndInstructionFixtures(int seats, bool stolen)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        await TriggerProductGame.Play(game, game.Alice, stolen ? game.Bob : game.Alice,
            new AttachedCombatDamageEventGame(), AttachedCombatDamageEventGame.Equipped,
            new JoinedInstructionGame(), JoinedInstructionGame.LifeThenReturn);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task TheTargetAndTheLaterReturnAreSeparateChoices(int seats, bool targetIt, bool returnIt)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, playersGame: true);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var sword = (Permanent)game.Place(you, Sword, ZoneType.Hand);
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var rival = game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        var noncreature = game.Place(you, "Forest", ZoneType.Graveyard);

        game.SetTurn(you);
        game.AddMana(you, "3");
        Assert.True(CardImplementation.IsPlayable(sword, out var refusal), refusal);
        Assert.True(await game.CastAsync(you, sword));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, sword.Zone);
        await Equip(game, sword, host);
        Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.True(Protection.HasProtectionFromColor(host, ManaColor.White));
        Assert.True(Protection.HasProtectionFromColor(host, ManaColor.Black));
        Assert.False(Protection.HasProtectionFromColor(host, ManaColor.Green));

        var targeting = 0;
        game.Script(you).OtherTargets = request =>
        {
            targeting++;
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Same(target, Assert.Single(request.LegalCandidates));
            Assert.Equal(20, you.LifeTotal);
            return targetIt ? [target] : [];
        };
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        if (targetIt) game.Script(you).QueueYesNo(returnIt);

        await KeywordLines.Fight(game, you, [host]);

        Assert.Equal(1, targeting);
        Assert.Equal(targetIt ? 1 : 0, decisions.Entries.Count(entry => entry.Decision is YesNo));
        Assert.Equal(23, you.LifeTotal);
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(returnIt ? ZoneType.Hand : ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Graveyard, rival.Zone);
        Assert.Equal(ZoneType.Graveyard, noncreature.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheEquipmentControllerOwnsTheTriggerEvenIfTheHostIsBorrowed(int seats, bool removeSword)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var sword = (Permanent)game.Place(you, Sword);
        var replacementHost = (Permanent)game.Place(you, "Hill Giant");
        var target = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        await Equip(game, sword, host);
        host.ChangeController(game.Bob);
        host.ClearSummoningSickness();
        game.Script(you).OtherTargets = offer =>
        {
            Assert.Same(target, Assert.Single(offer.LegalCandidates));
            return [target];
        };
        game.Script(you).QueueYesNo(true);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(you, firing.Controller);
            if (removeSword) game.Leave(sword, ZoneType.Exile);
            else sword.AttachTo(replacementHost);
            return PriorityAction.Pass;
        });

        var defender = seats == 2 ? you : game.Carol;
        await KeywordLines.Fight(game, game.Bob, defender, [host]);

        Assert.Equal(seats == 2 ? 19 : 23, you.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Contains(target, you.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2, "double strike", 2)]
    [InlineData(4, "double strike", 2)]
    [InlineData(2, "trample", 1)]
    [InlineData(4, "trample", 1)]
    [InlineData(2, "prevented", 0)]
    [InlineData(4, "prevented", 0)]
    [InlineData(2, "planeswalker", 0)]
    [InlineData(4, "planeswalker", 0)]
    [InlineData(2, "battle", 0)]
    [InlineData(4, "battle", 0)]
    public async Task OnlyPositiveCombatDamageToAPlayerFires(int seats, string combat, int times)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        var card = CardDefinition.Creature("Fixture attacker", "", 2, 2);
        if (combat == "double strike") card.WithKeyword("Double Strike");
        if (combat == "trample") card.WithKeyword("Trample");
        var host = game.Place(you, (Permanent)DefinitionBuild.Build(card.Build(), you));
        var sword = (Permanent)game.Place(you, Sword);
        await Equip(game, sword, host);
        game.Script(you).OtherTargets = _ => [];
        var hits = game.Record<CombatDamageDealtEvent>();
        if (combat == "trample")
        {
            var blocker = (Permanent)game.Place(foe, "Hill Giant");
            await KeywordLines.Fight(game, you, [host], (blocker, host));
        }
        else if (combat is "planeswalker" or "battle")
        {
            Permanent defender;
            if (combat == "battle")
            {
                game.Script(you).QueueChoice(_ => [foe]);
                defender = (Permanent)await game.EnterAsync(you, "Invasion of Gobakhan // Lightshield Array");
                await game.ResolveAsync();
                Assert.Equal(foe.Id, defender.BattleProtectorId);
                defender.Counters.Add(CounterType.Defense, 4);
            }
            else defender = (Permanent)game.Place(foe, "Karn, the Great Creator");

            game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(host, defender)]));
            await game.RunTurnAsync(you);
            Assert.Contains(hits, hit => hit.Source == host && hit.TargetCard == defender && hit.Amount > 0);
        }
        else
        {
            if (combat == "prevented") game.Services.Replacements.Register(new PreventAllCombatDamageShield());
            await KeywordLines.Fight(game, you, [host]);
        }

        Assert.Equal(times, hits.Count(hit => hit.Source == host && hit.TargetPlayer == foe && hit.Amount > 0));
        Assert.Equal(20 + 3 * times, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AHostThatDiesInTheHitCanAlreadyBeATarget(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var attacker = CardDefinition.Creature("Fixture trampler", "", 2, 2).WithKeyword("Trample").Build();
        var blocker = CardDefinition.Creature("Fixture blocker", "", 4, 1).Build();
        var host = game.Place(you, (Permanent)DefinitionBuild.Build(attacker, you));
        var blocks = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(blocker, game.Bob));
        var sword = (Permanent)game.Place(you, Sword);
        await Equip(game, sword, host);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(ZoneType.Graveyard, host.Zone);
            Assert.Same(host, Assert.Single(request.LegalCandidates));
            return [host];
        };
        game.Script(you).QueueYesNo(true);

        await KeywordLines.Fight(game, you, [host], (blocks, host));

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(23, you.LifeTotal);
        Assert.Equal(ZoneType.Hand, host.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheSwordAndAForkOfItsTriggerHaveIndependentChoices(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var sword = (Permanent)game.Place(you, Sword);
        using var scope = game.Game.EnterScope();
        var copy = TokenFactory.CreateCopies(sword, you, 1, game.Services.Zones).Single();
        await Equip(game, copy, host);
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueYesNo(false);
        SandboxGame? fork = null;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var original = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(copy, original.Source);
            fork = SandboxGame.From(game.Players, new GameRandom(62), seat =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (seat.Id == you.Id) script.QueueYesNo(true);
                return script;
            }, game.Services.Stack, game.Services.TurnState);
            Assert.True(fork.State.IsComplete);
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, you, [host]);

        Assert.NotNull(fork);
        var branch = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        var branchTarget = fork.State.CardMap[target.InstanceId];
        Assert.Same(branchTarget, Assert.Single(Assert.Single(branch.ChosenTargets)));
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(23, branch.Controller.LifeTotal);
        Assert.Equal(ZoneType.Hand, branchTarget.Zone);
        Assert.Equal(23, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 100)]
    [InlineData(true, 100)]
    public async Task BothBotsEquipAttackAndRecoverTheBetterCreature(bool client, int otherCreatures)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var sword = (Permanent)game.Place(you, Sword);
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        host.ClearSummoningSickness();
        var cheap = Enumerable.Range(0, otherCreatures)
            .Select(_ => game.Place(you, "Ornithopter", ZoneType.Graveyard)).ToArray();
        var expensive = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        game.SetTurn(you);
        // The engine bot needs floating activation mana (Project item 348966503).
        game.AddMana(you, "2");
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var before = Fingerprint();
        var equip = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(before, Fingerprint());
        Assert.Same(sword, equip.Ability.Source);
        Assert.True(await game.ActAsync(you, equip));
        await game.ResolveAsync();
        Assert.Same(host, sword.AttachedTo);

        var attack = await bot.DeclareAttackersAsync(game.Context(you), [host]);
        Assert.Same(host, Assert.Single(attack.Attackers).Attacker);
        await game.RunTurnAsync(you);

        Assert.Equal(23, you.LifeTotal);
        Assert.All(cheap, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal(ZoneType.Hand, expensive.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacementDoublesTheGainOnceAndLeavesTheReturnAvailable(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var sword = (Permanent)game.Place(you, Sword);
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        await ScenarioKit.PutReplacement(game, you, ScenarioKit.LifeGainReplacement);
        await Equip(game, sword, host);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueYesNo(true);

        await KeywordLines.Fight(game, you, [host]);

        Assert.Equal(26, you.LifeTotal);
        Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureOnlyRemovesTheTriggerWhenItsControllerLeaves(bool controllerLeaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var sword = (Permanent)game.Place(you, Sword);
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        await Equip(game, sword, host);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueYesNo(true);
        var leaving = controllerLeaves ? you : game.Bob;
        Task? departed = null;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            departed = game.Game.ConcedeWhenNextChecked(leaving);
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, you, game.Carol, [host]);
        await Assert.IsAssignableFrom<Task>(departed).WaitAsync(HangGuard.Bound);

        Assert.True(leaving.HasLost);
        Assert.Equal(controllerLeaves ? 20 : 23, you.LifeTotal);
        Assert.Equal(!controllerLeaves, you.Zones.Hand.GetCards().Contains(target));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnIllegalSoleTargetStopsLifeGainAndReturn(int seats, bool returnsToGraveyard)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var sword = (Permanent)game.Place(you, Sword);
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        await Equip(game, sword, host);
        game.Script(you).QueueTargets([target]);
        var sawTrigger = false;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(target, Assert.Single(Assert.Single(trigger.ChosenTargets)));
            Move(game, target, ZoneType.Exile);
            if (returnsToGraveyard) Move(game, target, ZoneType.Graveyard);
            sawTrigger = true;
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, you, [host]);

        Assert.True(sawTrigger);
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(returnsToGraveyard ? ZoneType.Graveyard : ZoneType.Exile, target.Zone);
    }

    private static async Task Equip(TestGame game, Permanent sword, Permanent host)
    {
        var player = game.Alice;
        game.SetTurn(player);
        game.AddMana(player, "2");
        Assert.True(await game.ActivateAsync(player, Assert.Single(sword.Abilities.OfType<EquipActivatedAbility>()), host));
        await game.ResolveAsync();
        Assert.Same(host, sword.AttachedTo);
        game.CheckStateBasedActions();
        host.ClearSummoningSickness();
    }

    private static void Move(TestGame game, Card card, ZoneType to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, to, card.Owner);
    }
}
