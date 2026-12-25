using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 508.7 — reselecting which player or permanent an attacking creature attacks.</summary>
public sealed class ReselectAttackInAGameTests
{
    private const string Signpost = "Misleading Signpost";
    private const string PortalMage = "Portal Mage";

    private static CombatPlan Attack(Permanent attacker, object defender) =>
        new([new AttackerDeclaration(attacker, defender)]);

    /// <summary><paramref name="chooser"/> flashes <paramref name="card"/> in during the declare attackers step, points
    /// its trigger at <paramref name="attacker"/> and answers <paramref name="pick"/>.</summary>
    private static List<IReadOnlyList<object>> Redirect(
        TestGame game, Player chooser, Card card, Permanent attacker, object? pick)
    {
        var offered = new List<IReadOnlyList<object>>();
        game.Script(chooser).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(chooser, "2U");
            game.Script(chooser).QueueTargets([attacker]);
            game.Script(chooser).QueueChoice(candidates =>
            {
                offered.Add(candidates.ToArray());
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

    /// <summary>CR 800.4a: the chooser leaves with the question open, or the chosen player leaves afterwards.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerLeavingLeavesTheGameGoingOn(bool chooserLeaves)
    {
        using var game = Table(4);
        var wurm = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var card = game.Place(game.Carol, Signpost, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(Attack(wurm, game.Bob));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            game.Script(game.Carol).QueueTargets([wurm]);
            game.Script(game.Carol).QueueChoice(_ =>
            {
                if (chooserLeaves) game.Game.ConcedeWhenNextChecked(game.Carol);
                else game.Game.ConcedeWhenNextChecked(game.Players[3]);
                return [game.Players[3]];
            });
            return new PriorityAction.CastSpell(card, []);
        });
        var bob = game.Bob.LifeTotal;
        var dave = game.Players[3].LifeTotal;

        await Turn(game, game.Alice);

        var lost = chooserLeaves ? game.Carol : game.Players[3];
        lost.HasLost.Should().BeTrue();
        // The concession takes effect after the answer, so the attack has moved: it hits the chosen player,
        // or nobody when that player is the one gone.
        game.Bob.LifeTotal.Should().Be(bob);
        if (chooserLeaves) game.Players[3].LifeTotal.Should().Be(dave - 6);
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
