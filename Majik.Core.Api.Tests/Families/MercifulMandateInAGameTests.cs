using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Untap all creatures you control. If it's a combat phase, you may end the combat phase." (CR 608.2c, 725.2),
/// played through whole turns.</summary>
public sealed class MercifulMandateInAGameTests
{
    private static readonly string[] Library = ["Forest", "Forest", "Forest", "Forest", "Forest"];

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: Library);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ResetTurnState();
        return creature;
    }

    private static List<StepStateType> Steps(TestGame game)
    {
        var seen = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => seen.Add(e.StepType));
        return seen;
    }

    // Bob casts it while Alice attacks him, after blockers.
    private static void CastAfterBlocks(TestGame game, Player caster, Action<Card> cast)
    {
        game.Script(caster).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var card = game.Place(caster, "Merciful Mandate", ZoneType.Hand);
            game.AddMana(caster, "CW");
            cast(card);
            return new PriorityAction.CastSpell(card, []);
        });
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task InAnOpposingAttack_ItUntapsAndItsCasterMayEndTheCombat(int seats, bool accept)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var steps = Steps(game);
        var attacker = Ready(game, alice, "Hill Giant");
        var mine = Ready(game, bob, "Grizzly Bears");
        mine.Tap();
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));
        Card? mandate = null;
        CastAfterBlocks(game, bob, card => mandate = card);
        game.Script(bob).QueueYesNo(accept);

        await game.RunTurnAsync(alice);

        mine.IsTapped.Should().BeFalse();
        attacker.IsTapped.Should().BeTrue("only the caster's creatures are untapped");
        game.Script(bob).YesNoAsked.Should().Equal("End the combat phase?");
        bob.LifeTotal.Should().Be(accept ? 20 : 17);
        mandate!.Zone.Should().Be(accept ? ZoneType.Exile : ZoneType.Graveyard);
        steps.Contains(StepStateType.CombatDamage).Should().Be(!accept);
        steps.Should().Contain([StepStateType.PostCombatMain, StepStateType.End]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OutsideCombat_ItOnlyUntaps(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var mine = Ready(game, alice, "Grizzly Bears");
        Card? mandate = null;
        game.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            mine.Tap();
            mandate = game.Place(alice, "Merciful Mandate", ZoneType.Hand);
            game.AddMana(alice, "CW");
            return new PriorityAction.CastSpell(mandate, []);
        });

        await game.RunTurnAsync(alice);

        mine.IsTapped.Should().BeFalse();
        game.Script(alice).YesNoAsked.Should().BeEmpty();
        mandate!.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2, "heuristic")]
    [InlineData(4, "heuristic")]
    [InlineData(2, "mcts")]
    [InlineData(4, "mcts")]
    public async Task ABotUnderAttackCastsItAndEndsTheCombat(int seats, string strategy)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 2; i++) game.Place(bob, "Plains");
        var mandate = game.Place(bob, "Merciful Mandate", ZoneType.Hand);
        var attacker = Ready(game, alice, "Hill Giant");
        game.SetAgent(bob, Majik.Bot.BotSeat.Create(bob, "Burn", 1, strategy));
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));

        await game.RunTurnAsync(alice);

        bob.LifeTotal.Should().Be(20);
        mandate.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndedAtTheBeginningOfCombat_NoAttackIsDeclared(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var steps = Steps(game);
        Ready(game, alice, "Hill Giant");
        game.Script(alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            var card = game.Place(alice, "Merciful Mandate", ZoneType.Hand);
            game.AddMana(alice, "CW");
            return new PriorityAction.CastSpell(card, []);
        });
        game.Script(alice).QueueYesNo(true);

        await game.RunTurnAsync(alice);

        steps.Should().NotContain(StepStateType.DeclareAttackers).And.Contain(StepStateType.PostCombatMain);
        bob.LifeTotal.Should().Be(20);
    }

    // CR 707.10, 109.5: the copy's "you" is its controller, who is asked and whose creatures it untaps.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyAsksItsOwnController(int seats)
    {
        using var game = NewGame(seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var attacker = Ready(game, alice, "Hill Giant");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, bob)]));
        CastAfterBlocks(game, bob, _ => { });
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => PriorityAction.Pass);
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var original = game.Services.Stack.GetAll().Single();
            var copier = game.Place(alice, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(alice, "RR");
            game.Script(alice).QueueTargets([original]);
            return new PriorityAction.CastSpell(copier, []);
        });
        game.Script(alice).QueueYesNo(false);
        game.Script(bob).QueueYesNo(true);

        await game.RunTurnAsync(alice);

        attacker.IsTapped.Should().BeFalse("the copy untaps its controller's creature");
        game.Script(alice).YesNoAsked.Should().Equal("End the combat phase?");
        game.Script(bob).YesNoAsked.Should().Equal("End the combat phase?");
        bob.LifeTotal.Should().Be(20);
    }

    // Bob's bot answers for a Merciful Mandate cast while Carol, or Bob himself, is attacked.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABotTakesTheOfferOnlyWhenItIsAttacked(bool attacked)
    {
        using var game = NewGame(4);
        var (alice, bob) = (game.Alice, game.Bob);
        var defender = attacked ? bob : game.Players[2];
        var attacker = Ready(game, alice, "Hill Giant");
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, defender)]));
        Card? mandate = null;
        CastAfterBlocks(game, bob, card => mandate = card);
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ => PriorityAction.Pass);
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.SetAgent(bob, Majik.Bot.BotSeat.Create(bob, "Burn", 1));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        mandate!.Zone.Should().Be(attacked ? ZoneType.Exile : ZoneType.Graveyard);
        defender.LifeTotal.Should().Be(attacked ? 20 : 17);
    }
}
