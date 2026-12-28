using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProtectedAttackPairsInAGameTests
{
    [Fact]
    public async Task AttackingEntryAndReselectionIgnoreTheDeclarationRestriction()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Blazing Archon");
        var attacker = (Permanent)game.Place(game.Bob, "Adeline, Resplendent Cathar");
        var redirect = game.Place(game.Carol, "Portal Mage", ZoneType.Hand);
        game.SetTurn(game.Bob, turn: 5);
        attacker.ClearSummoningSickness();
        Assert.DoesNotContain(game.Alice, Request(game.Bob).DefendersFor(attacker));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            game.Script(game.Carol).QueueTargets([attacker]);
            game.Script(game.Carol).QueueChoice(options =>
            {
                Assert.Contains(game.Alice, options);
                return [game.Alice];
            });
            return new PriorityAction.CastSpell(redirect, []);
        });
        var declarations = game.Record<CreatureAttacksEvent>();
        var redirects = game.Record<AttackTargetChangedEvent>();
        await game.PlayOnAsync(game.Bob, 5, 5);
        Assert.Same(game.Carol, Assert.Single(declarations).DefendingPlayer);
        Assert.Same(game.Alice, Assert.Single(redirects).DefendingPlayer);
        // The Human entered attacking Alice and Adeline was redirected to her.
        Assert.Equal(15, game.Alice.LifeTotal);
    }

    [Fact]
    public void ACopyHasItsOwnRestrictionUntilItPhasesOutOrTurnsFaceDown()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var original = (Permanent)game.Place(game.Alice, "Blazing Archon");
        var copy = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var effects = game.Services.Effects;
        CopyEffects.RegisterCopy(effects, copy, original, expiresAtEndOfTurn: true);
        game.Leave(original, ZoneType.Graveyard);
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Carol));
        PhaseGroups.Apply([copy], []);
        Assert.Null(effects.ForbiddenAttack(attacker, game.Carol));
        PhaseGroups.Apply([], [copy]);
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Carol));
        copy.MarkFaceDown();
        Assert.Null(effects.ForbiddenAttack(attacker, game.Carol));
    }

    [Fact]
    public async Task WhenTheProtectedPlayerLeavesTheEffectExpiresAtTheirWouldBeTurn()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await CastShield(game, game.Alice, Shield);
        var effects = game.Services.Effects;
        var shield = Assert.IsAssignableFrom<ContinuousEffect>(effects.ForbiddenAttack(attacker, game.Alice));
        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        Assert.Contains(shield, effects.RegisteredEffects);
        Assert.False(effects.ExpireAtControllersNextTurnStart(game.Bob, 2));
        Assert.Contains(shield, effects.RegisteredEffects);
        Assert.True(effects.ExpireAtControllersNextTurnStart(game.Alice, 3));
        Assert.DoesNotContain(shield, effects.RegisteredEffects);
    }

    [Fact]
    public async Task ThePlayerNamedByADamageTriggerIsBoundOnlyDuringTheirNextTurn()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Definition("Shield Herald", "Creature — Human Wizard",
            "Whenever this creature deals combat damage to a player, that player can't attack you or permanents you control during their next turn."),
            game.Alice));
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var walker = (Permanent)game.Place(game.Alice, "Jace Beleren");
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(18, game.Bob.LifeTotal);
        var effects = game.Services.Effects;
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
        effects.BeginTurn(game.Carol, 6);
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
        effects.ExpireEndOfTurn();
        effects.BeginTurn(game.Bob, 7);
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.NotNull(effects.ForbiddenAttack(attacker, walker));
        Assert.Null(effects.ForbiddenAttack(ally, game.Alice));
        effects.ExpireEndOfTurn();
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
    }

    [Fact]
    public async Task AReturningCardIsNotTheObjectBoundByTheEarlierSpell()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var counter = new Majik.Core.Counters.CounterType("Vow");
        attacker.Counters.Add(counter);
        await CastShield(game, game.Alice,
            "Target creature can't attack you for as long as it has a vow counter on it.", attacker);
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));

        var before = attacker.Ref;
        game.Leave(attacker, ZoneType.Exile);
        var returned = await game.EnterAsync(game.Bob, attacker);
        returned.Counters.Add(counter);
        Assert.NotEqual(before, returned.Ref);
        Assert.Null(game.Services.Effects.ForbiddenAttack(returned, game.Alice));
    }

    [Fact]
    public async Task TheReturnAttackForecastCountsOnlyTheRestrictionsThatWillStillApply()
    {
        using var game = new TestGame(alice: new(Life: 5));
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        Assert.True(OpponentThreat.CanWinSoon(game.Alice, game.Bob));

        await CastShield(game, game.Alice, "Creatures can't attack you this turn.");
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(attacker, game.Alice));
        Assert.True(OpponentThreat.CanWinSoon(game.Alice, game.Bob));

        game.Services.Effects.ExpireEndOfTurn();
        await CastShield(game, game.Alice, Shield);
        Assert.False(OpponentThreat.CanWinSoon(game.Alice, game.Bob));
    }

    /// <summary>CR 514.2, 611.2a. Bob's creature is no threat for his next turn only if what holds it lasts that long.</summary>
    [Fact]
    public void TheForecastPassesOverABanOnAttackingAnyoneThatEndsBeforeTheNextTurn()
    {
        using var game = new TestGame(alice: new(Life: 5), carol: new());
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var effects = game.Services.Effects;
        Check(RuleEffects.Cant(CombatRestriction.CannotAttack, attacker), threat: true);
        Check(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, attacker, game.Bob), threat: true);
        Check(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, attacker, game.Alice), threat: false);
        Check(RuleEffects.Cant(CombatRestriction.CannotAttack, attacker, untilEndOfTurn: false), threat: false);

        void Check(ContinuousEffect ban, bool threat)
        {
            effects.Register(ban);
            Assert.True(CombatDeclarationRules.ForbiddenToAttack(attacker, effects));
            Assert.Equal(threat, OpponentThreat.CanWinSoon(game.Alice, game.Bob));
            effects.Unregister(ban);
        }
    }

    [Fact]
    public void ABanDuringTheirNextTurnCountsInTheForecastUntilThatTurnHasBegun()
    {
        using var game = new TestGame(alice: new(Life: 5), carol: new());
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var effects = game.Services.Effects;
        // Made during Bob's own turn: the turn after that one is the next (CR 611.2a).
        effects.BeginTurn(game.Bob, 6);
        effects.Register(RuleEffects.ForbidsAttackFor(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), null, game.Alice,
            AttackedKinds.Player, DurationDef.DuringTheirNextTurn, attackerController: game.Bob));
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.False(OpponentThreat.CanWinSoon(game.Alice, game.Bob));
        effects.ExpireEndOfTurn();
        effects.BeginTurn(game.Bob, 9);
        Assert.NotNull(effects.ForbiddenAttack(attacker, game.Alice));
        Assert.True(OpponentThreat.CanWinSoon(game.Alice, game.Bob));
        effects.ExpireEndOfTurn();
        Assert.Null(effects.ForbiddenAttack(attacker, game.Alice));
    }
}
