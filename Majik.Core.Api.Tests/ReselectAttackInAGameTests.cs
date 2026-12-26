using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 508.7 — reselecting which player or permanent an attacking creature attacks.</summary>
[WholeCards.OwnCardRows("whose attack each of the two cards moves, and to what; the other cards are attackers and defenders")]
public sealed class ReselectAttackInAGameTests
{
    private const string Signpost = "Misleading Signpost";
    private const string PortalMage = "Portal Mage";

    private static CombatPlan Attack(Permanent attacker, object defender) =>
        new([new AttackerDeclaration(attacker, defender)]);

    /// <summary><paramref name="chooser"/> flashes <paramref name="card"/> in during the declare attackers step, points
    /// its trigger at <paramref name="attacker"/> and answers <paramref name="pick"/>.</summary>
    private static List<IReadOnlyList<object>> Redirect(
        TestGame game, Player chooser, Card card, Permanent attacker, object? pick, Action? whenAsked = null)
    {
        var offered = new List<IReadOnlyList<object>>();
        game.Script(chooser).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(chooser, "2U");
            game.Script(chooser).QueueTargets([attacker]);
            game.Script(chooser).QueueChoice(candidates =>
            {
                offered.Add(candidates.ToArray());
                whenAsked?.Invoke();
                return pick is null ? [] : [pick];
            });
            return new PriorityAction.CastSpell(card, []);
        });
        return offered;
    }

    private static Task Turn(TestGame game, Player active) => game.PlayOnAsync(active, 5, 5);

    private static TestGame Table(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    [Theory]
    [InlineData(Signpost)]
    [InlineData(PortalMage)]
    public async Task ARedirectedAttackerIsBlockedByAndDamagesTheNewPlayer(string name)
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, name, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var attacks = game.Record<CreatureAttacksEvent>();
        var changes = game.Record<AttackTargetChangedEvent>();
        var offered = Redirect(game, game.Carol, card, wurm, game.Players[3]);

        await Turn(game, game.Alice);

        offered.Should().ContainSingle().Which.Should().BeEquivalentTo(new object[] { game.Bob, game.Carol, game.Players[3] });
        game.Players[3].LifeTotal.Should().Be(game.Bob.LifeTotal - 6);
        attacks.Should().ContainSingle();
        changes.Should().ContainSingle().Which.DefendingPlayer.Should().BeSameAs(game.Players[3]);
        card.Zone.Should().Be(ZoneType.Battlefield);
        // CR 508.7a: it attacked the player chosen as it was declared, and no other.
        game.Game.Services.TurnState.OpponentsAttackedThisTurnBy(game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task ThePlayersRecordedAsAttackedAreTheDeclaredOnes()
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        Redirect(game, game.Carol, card, wurm, game.Players[3]);
        IReadOnlyList<Guid>? attacked = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            attacked = game.Game.Combat!.OpponentsAttackedBy(game.Alice);
            game.Game.Combat.DefendingPlayerOf(wurm).Should().BeSameAs(game.Players[3]);
            return PriorityAction.Pass;
        });

        await Turn(game, game.Alice);

        attacked.Should().Equal(game.Bob.Id);
    }

    [Fact]
    public async Task WithOneDefenderAndNoPlaneswalkerThereIsNothingToChoose()
    {
        using var game = Table(2);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Bob, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var changes = game.Record<AttackTargetChangedEvent>();
        var offered = Redirect(game, game.Bob, card, wurm, game.Alice);
        var life = game.Bob.LifeTotal;

        await Turn(game, game.Alice);

        offered.Should().BeEmpty();
        changes.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(life - 6);
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlaneswalkerOfAnOpponentMayBeChosenAndOneOfTheAttackersControllerMayNot(int seats)
    {
        using var game = Table(seats);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var own = (Permanent)game.Place(game.Alice, "Jace Beleren");
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        var card = game.Place(game.Bob, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var offered = Redirect(game, game.Bob, card, wurm, walker);
        var life = game.Bob.LifeTotal;

        await Turn(game, game.Alice);

        offered.Should().ContainSingle().Which.Should().Contain(walker).And.NotContain(own).And.NotContain(game.Alice);
        game.Bob.LifeTotal.Should().Be(life);
        walker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task DecliningLeavesTheAttackAsItWas()
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var changes = game.Record<AttackTargetChangedEvent>();
        var offered = Redirect(game, game.Carol, card, wurm, null);
        var life = game.Bob.LifeTotal;

        await Turn(game, game.Alice);

        offered.Should().ContainSingle();
        changes.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(life - 6);
    }

    /// <summary>CR 508.7b: restrictions, requirements and costs of the declaration do not apply.</summary>
    [Fact]
    public async Task AnAttackTaxDoesNotStopTheReselection()
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        game.Place(game.Carol, "Ghostly Prison");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        Redirect(game, game.Carol, card, wurm, game.Carol);
        var life = game.Carol.LifeTotal;

        await Turn(game, game.Alice);

        game.Carol.LifeTotal.Should().Be(life - 6);
    }

    /// <summary>CR 508.5: "defending player" of an ability of the attacking creature is the new one.</summary>
    [Fact]
    public async Task AnAttackTriggerStillOnTheStackReadsTheNewDefendingPlayer()
    {
        using var game = Table(3);
        var crusher = (Permanent)game.Place(game.Alice, "Ulamog's Crusher");
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = game.Place(game.Carol, "Grizzly Bears");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(crusher, game.Bob));
        Redirect(game, game.Carol, card, crusher, game.Carol);
        var life = game.Carol.LifeTotal;

        await Turn(game, game.Alice);

        // Annihilator 2: the permanents of the player attacked as it resolves.
        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        game.Carol.LifeTotal.Should().Be(life - 8);
    }

    [Theory]
    [InlineData(StepStateType.BeginningOfCombat)]
    [InlineData(StepStateType.DeclareBlockers)]
    [InlineData(StepStateType.PreCombatMain)]
    public async Task ItDoesNotTriggerWhenItEntersInAnotherStep(StepStateType step)
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var targeted = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Carol).QueuePriorityAt(step, _ =>
        {
            game.AddMana(game.Carol, "2U");
            return new PriorityAction.CastSpell(card, []);
        });

        await Turn(game, game.Alice);

        card.Zone.Should().Be(ZoneType.Battlefield);
        targeted.Should().BeEmpty();
    }

    private static IPlayerAgent Bot(Player player, bool heuristic) => heuristic
        ? new HeuristicBotAgent()
        : new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Burn", PrioritySearchEnabled: false));

    // The Signpost enters in the declare attackers step under a bot, which picks the target and answers the question.
    private static async Task<List<AttackTargetChangedEvent>> BotControlsAsync(
        TestGame game, Player bot, bool heuristic, params (Permanent Attacker, object Defender)[] attacks)
    {
        var post = game.Place(bot, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        var changes = game.Record<AttackTargetChangedEvent>();
        var declared = new CombatPlan(attacks.Select(a => new AttackerDeclaration(a.Attacker, a.Defender)).ToList());
        game.Script(game.Alice).QueueAttackers(declared);
        game.Script(ReferenceEquals(bot, game.Alice) ? game.Bob : game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            // Set now, after the attack was declared by script.
            game.SetAgent(bot, Bot(bot, heuristic));
            game.Enter(bot, post);
            return PriorityAction.Pass;
        });
        await Turn(game, game.Alice);
        post.Zone.Should().Be(ZoneType.Battlefield);
        return changes;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotMovesTheAttackerAimedAtItToTheGreatestThreat(bool heuristic)
    {
        using var game = Table(4);
        var atCarol = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var atBob = (Permanent)game.Place(game.Alice, "Craw Wurm");
        game.Place(game.Players[3], "Craw Wurm");
        game.Place(game.Players[3], "Craw Wurm");

        var changes = await BotControlsAsync(game, game.Carol, heuristic, (atCarol, game.Carol), (atBob, game.Bob));

        var change = changes.Should().ContainSingle().Which;
        change.Attacker.Should().BeSameAs(atCarol);
        change.DefendingPlayer.Should().BeSameAs(game.Players[3]);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public async Task ABotLeavesAnAttackThatIsNotAimedAtItAndCannotMoveOneWithNowhereElseToGo(bool heuristic, int seats)
    {
        using var game = Table(seats);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var chooser = seats == 2 ? game.Bob : game.Carol;

        (await BotControlsAsync(game, chooser, heuristic, (wurm, game.Bob))).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotAtTwoSeatsMovesTheAttackToSaveItsPlaneswalker(bool heuristic)
    {
        using var game = Table(2);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");

        var changes = await BotControlsAsync(game, game.Bob, heuristic, (wurm, walker));

        changes.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker.Should().BeSameAs(game.Bob);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotMovesItsOwnAttackerToThePlayerWithFewerBlockers(bool heuristic)
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        game.Place(game.Bob, "Grizzly Bears");

        var changes = await BotControlsAsync(game, game.Alice, heuristic, (wurm, game.Bob));

        changes.Should().ContainSingle().Which.DefendingPlayer.Should().BeSameAs(game.Carol);
    }

    // The callback runs while <paramref name="card"/>'s trigger is on the stack with its target chosen.
    private static void WithTheTriggerOnTheStack(TestGame game, Card card, Action act)
    {
        var done = false;
        for (var i = 0; i < 8; i++)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (!done && game.Services.Stack.Top is Majik.Core.Abilities.TriggeredAbility trigger
                    && ReferenceEquals(trigger.Source, card))
                {
                    done = true;
                    act();
                }
                return PriorityAction.Pass;
            });
        }
    }

    [Fact]
    public async Task ATargetThatIsGoneWhenTheTriggerResolvesDoesNothing()
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var offered = Redirect(game, game.Carol, card, wurm, game.Carol);
        WithTheTriggerOnTheStack(game, card, () => game.Leave(wurm, ZoneType.Exile));
        var changes = game.Record<AttackTargetChangedEvent>();

        await Turn(game, game.Alice);

        offered.Should().BeEmpty();
        changes.Should().BeEmpty();
    }

    /// <summary>CR 506.4c: the planeswalker it was moved to leaves before damage.</summary>
    [Fact]
    public async Task APlaneswalkerChosenAndThenGoneTakesNoDamageAndPassesNoneOn()
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var walker = (Permanent)game.Place(game.Carol, "Jace Beleren");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        Redirect(game, game.Carol, card, wurm, walker);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Leave(walker, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        var bob = game.Bob.LifeTotal;
        var carol = game.Carol.LifeTotal;

        await Turn(game, game.Alice);

        game.Bob.LifeTotal.Should().Be(bob);
        game.Carol.LifeTotal.Should().Be(carol);
    }

    /// <summary>CR 104.3a, 800.4a: a player leaves while the question is open. The chooser's ability goes with them;
    /// without another player the chooser is asked again, of what is left.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerWhoLeavesAtTheQuestionLeavesAtOnce(bool chooserLeaves)
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        var leaving = chooserLeaves ? game.Carol : game.Players[3];
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        var offered = Redirect(game, game.Carol, card, wurm, game.Players[3], () => game.Game.ConcedeWhenNextChecked(leaving));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Script(game.Carol).QueueChoice(candidates =>
            {
                offered.Add(candidates.ToArray());
                return [game.Carol];
            });
            return PriorityAction.Pass;
        });
        var bob = game.Bob.LifeTotal;
        var carol = game.Carol.LifeTotal;
        var dave = game.Players[3].LifeTotal;

        await Turn(game, game.Alice);

        leaving.HasLost.Should().BeTrue();
        offered.Should().HaveCount(chooserLeaves ? 1 : 2);
        if (!chooserLeaves) offered[1].Should().BeEquivalentTo(new object[] { game.Bob, game.Carol });
        game.Bob.LifeTotal.Should().Be(chooserLeaves ? bob - 6 : bob);
        if (!chooserLeaves) game.Carol.LifeTotal.Should().Be(carol - 6);
        game.Players[3].LifeTotal.Should().Be(dave);
    }

    /// <summary>CR 800.4e: the player it was moved to leaves before damage.</summary>
    [Fact]
    public async Task AChosenPlayerWhoLeavesBeforeDamagePassesNoneOn()
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        Redirect(game, game.Carol, card, wurm, game.Players[3]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Game.ConcedeWhenNextChecked(game.Players[3]);
            return PriorityAction.Pass;
        });
        var life = game.Bob.LifeTotal;

        await Turn(game, game.Alice);

        game.Players[3].HasLost.Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(life);
        game.Carol.LifeTotal.Should().Be(life);
    }

    /// <summary>CR 508.7c, 310.9: a battle an opponent of the attacker's controller protects, whoever controls it, and
    /// none that player protects.</summary>
    [Fact]
    public async Task ABattleIsChosenByWhoProtectsIt()
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var hers = await Battle(game, game.Alice, protector: game.Carol);
        var hisForAlice = await Battle(game, game.Bob, protector: game.Alice);
        var card = game.Place(game.Bob, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(bears, game.Bob));
        var offered = Redirect(game, game.Bob, card, bears, hers);
        Player? defending = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            defending = game.Game.Combat!.DefendingPlayerOf(bears);
            return PriorityAction.Pass;
        });
        var defense = hers.Counters.All.Values.Sum();
        var bob = game.Bob.LifeTotal;
        var carol = game.Carol.LifeTotal;

        await Turn(game, game.Alice);

        offered.Should().ContainSingle().Which.Should()
            .BeEquivalentTo(new object[] { game.Bob, game.Carol, hers }).And.NotContain(hisForAlice);
        defending.Should().BeSameAs(game.Carol);
        hers.Counters.All.Values.Sum().Should().Be(defense - 2);
        game.Bob.LifeTotal.Should().Be(bob);
        game.Carol.LifeTotal.Should().Be(carol);
        wurm.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task<Permanent> Battle(TestGame game, Player controller, Player protector)
    {
        game.Script(controller).QueueChoice(_ => [protector]);
        var battle = (Permanent)await game.EnterAsync(controller, "Invasion of Gobakhan // Lightshield Array");
        battle.BattleProtectorId.Should().Be(protector.Id);
        await game.ResolveAsync();
        return battle;
    }

    /// <summary>CR 702.11b, 702.21a: the creature is targeted as by any other ability.</summary>
    [Theory]
    [InlineData("Conifer Strider")]
    [InlineData("Hulking Raptor")]
    public async Task AnAttackerIsProtectedByItsHexproofOrWard(string name)
    {
        using var game = Table(3);
        var attacker = (Permanent)game.Place(game.Alice, name);
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(attacker, game.Bob));
        var offered = Redirect(game, game.Carol, card, attacker, game.Carol);
        var life = game.Bob.LifeTotal;

        await Turn(game, game.Alice);

        card.Zone.Should().Be(ZoneType.Battlefield);
        offered.Should().BeEmpty();
        game.Bob.LifeTotal.Should().BeLessThan(life);
    }

    /// <summary>CR 508.5, 508.7a: a copy of the game made after the reselection, with an attack trigger still on the
    /// stack, reads the new defending player for it and for damage, and the declared one for who was attacked.</summary>
    [Fact]
    public async Task ACopyOfTheGameKeepsBothTheDeclaredAndTheNewTarget()
    {
        using var game = Table(3);
        var attacker = (Permanent)game.Place(game.Alice, "Falkenrath Perforator");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(attacker, game.Bob));
        Redirect(game, game.Carol, card, attacker, game.Carol);
        var life = game.Carol.LifeTotal;
        Majik.Core.Simulation.SandboxGame? fork = null;
        var changes = game.Record<AttackTargetChangedEvent>();
        for (var i = 0; i < 6; i++)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (changes.Count == 1 && fork is null)
                    fork = Families.PutCountersCostInAGameTests.Fork(Families.PutCountersCostInAGameTests.Fork(game.Game).Game);
                return PriorityAction.Pass;
            });
        }

        await Turn(game, game.Alice);

        fork.Should().NotBeNull();
        fork!.State.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.State.CardMap[attacker.InstanceId];
        var combat = fork.Game.Combat!;
        combat.DefendingPlayerOf(copy)!.Id.Should().Be(game.Carol.Id);
        combat.OpponentsAttackedBy(fork.Game.Players[0]).Should().Equal(game.Bob.Id);
        var trigger = fork.Game.Services.Stack.GetAll().OfType<Majik.Core.Abilities.TriggeredAbility>()
            .Single(t => ReferenceEquals(t.Source, copy));
        trigger.DefendingPlayer!.Id.Should().Be(game.Carol.Id);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        fork.Game.Players[2].LifeTotal.Should().Be(life - 1);
        fork.Game.Players[1].LifeTotal.Should().Be(life);
    }

    /// <summary>CR 508.5, 608.2b: a creature of the first defending player, targeted as one "defending player controls",
    /// is an illegal target once the attack has moved.</summary>
    [Fact]
    public async Task ATargetTheDefendingPlayerControlsIsIllegalAfterTheMove()
    {
        using var game = Table(3);
        var whelp = (Permanent)game.Place(game.Alice, "Hellkite Whelp");
        var lions = game.Place(game.Bob, "Savannah Lions");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(whelp, game.Bob));
        game.Script(game.Alice).QueueTargets([lions]);
        Redirect(game, game.Carol, card, whelp, game.Carol);

        await Turn(game, game.Alice);

        lions.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>The commands a client sends, at two and four seats: the question, the event's payload, a concession at the
    /// question, and the same game again from its save.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AClientAnswersLeavesAndReplays(int seats, bool concede)
    {
        LiveTable Position()
        {
            Seat attacks = new(Battlefield: ["Craw Wurm"]), chooses = new(Hand: [Signpost], Battlefield: ["Island", "Island", "Island", "Jace Beleren"]);
            var made = seats == 2 ? LiveTable.Create(attacks, chooses) : LiveTable.Create(attacks, new Seat(), chooses, new Seat());
            foreach (var creature in made.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()) creature.ClearSummoningSickness();
            return made;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(508));
        var table = Position();
        using var facade = table.Facade;
        var chooser = seats == 2 ? table.Bob : table.Carol;
        var goal = seats == 2 ? chooser.Zones.Battlefield.CardsView.Single(c => c.Name == "Jace Beleren").InstanceId : facade.Seats[3].Id;
        var post = table.In(chooser, ZoneType.Hand, Signpost);
        var wurm = table.In(table.Alice, ZoneType.Battlefield, "Craw Wurm");
        table.Attack.Add(wurm.InstanceId);
        bool Asks(PromptDto p) => p.Label == "Choose what Craw Wurm is attacking" || p.ChoiceView?.Kind == "PickOne";
        table.ChoiceAnswer = p => Asks(p) ? new ChoiceCommand("PickOne", [goal]) : null;
        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (!concede || departure is not null || !Asks(p)) return false;
            departure = facade.ConcedeAsync(chooser.Id);
            return true;
        };
        var changes = new List<EventDto>();
        using var events = facade.Subscribe(e => { if (e.Type == nameof(AttackTargetChangedEvent)) changes.Add(e); });
        var life = facade.Seats.Select(s => s.LifeTotal).ToArray();

        await table.RunAsync(_ => null, p => p.PlayerId == chooser.Id && post.Zone == ZoneType.Hand
            && facade.CurrentPhase == StepStateType.DeclareAttackers ? LiveTable.Cast(post) : null).WaitAsync(HangGuard.Bound);
        if (departure is not null) await departure.WaitAsync(HangGuard.Bound);

        table.Problems.Should().BeEmpty();
        var asked = table.Prompts.Where(Asks).ToList();
        asked.Should().ContainSingle("nobody else is asked").Which.PlayerId.Should().Be(chooser.Id);
        asked[0].ChoiceOptions!.Select(o => o.Id).Should().Contain(goal).And.NotContain(table.Alice.Id);
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
        chooser.HasLost.Should().Be(concede);
        table.Bob.LifeTotal.Should().Be(life[1] - (concede ? 6 : 0));
        if (concede) changes.Should().BeEmpty();
        else
        {
            var told = changes.Should().ContainSingle().Which.Payload;
            told.GetProperty("attackerId").GetGuid().Should().Be(wurm.InstanceId);
            told.GetProperty("defendingPlayerId").GetGuid().Should().Be(seats == 2 ? chooser.Id : goal);
            (told.TryGetProperty("defendingPermanentId", out var permanent) && permanent.ValueKind == System.Text.Json.JsonValueKind.String
                ? permanent.GetGuid() : (Guid?)null).Should().Be(seats == 2 ? goal : null);
            if (seats == 4) facade.Seats[3].LifeTotal.Should().Be(life[3] - 6);
        }

        var saved = System.Text.Json.JsonSerializer.Deserialize<GameSnapshot>(System.Text.Json.JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(508));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Seats.Select(s => (s.LifeTotal, s.HasLost)).Should().Equal(facade.Seats.Select(s => (s.LifeTotal, s.HasLost)));
    }

    [Fact]
    public async Task BlockersAreDeclaredByTheNewPlayerAndTheTappedAttackerStaysBlockedByThem()
    {
        using var game = Table(3);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var bear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        Redirect(game, game.Carol, card, wurm, game.Carol);
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new BlockerDeclaration(bear, wurm)]));
        var life = game.Carol.LifeTotal;

        await Turn(game, game.Alice);

        bear.Zone.Should().Be(ZoneType.Graveyard);
        game.Carol.LifeTotal.Should().Be(life);
    }
}
