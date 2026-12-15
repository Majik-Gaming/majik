using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class ExaltedInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceDestroyedBeforeDeclarationOrInResponse(bool inResponse)
    {
        using var game = CombatGame();
        var source = (Permanent)game.Place(game.Alice, Noble);
        var attacker = (Creature)game.Place(game.Alice, Memnite);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        Attack(game, game.Alice, game.Bob, attacker);
        CastAt(game, game.Bob, inResponse ? StepStateType.DeclareAttackers : StepStateType.BeginningOfCombat, bolt, "R", source);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(inResponse ? 18 : 19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task BothPendingTriggersResolveAfterASweeperDestroysTheSources()
    {
        using var game = CombatGame();
        var noble = game.Place(game.Alice, Noble);
        var ignoble = game.Place(game.Alice, "Ignoble Hierarch");
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        var stone = game.Place(game.Bob, "Oblivion Stone");
        var sweep = stone.Abilities.OfType<IActivatedAbility>().Last();
        Attack(game, game.Alice, game.Bob, arbor);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Bob, "CCCCC");
            return new PriorityAction.ActivateAbility(sweep, []);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, stone.Zone);
        Assert.Equal(ZoneType.Graveyard, noble.Zone);
        Assert.Equal(ZoneType.Graveyard, ignoble.Zone);
        Assert.Equal(ZoneType.Battlefield, arbor.Zone);
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task RegenerationRemovesTheAttackerFromCombat_AndTheTriggerStillPumpsIt()
    {
        using var game = CombatGame();
        var attacker = (Creature)game.Place(game.Alice, "Duty-Bound Dead");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var regenerate = Assert.Single(attacker.Abilities.OfType<IActivatedAbility>());
        var original = attacker.Ref;
        Attack(game, game.Alice, game.Bob, attacker);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Alice, "CCCB");
            return new PriorityAction.ActivateAbility(regenerate, []);
        });
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        CastAt(game, game.Bob, StepStateType.DeclareAttackers, bolt, "R", attacker);
        var bonuses = RecordCombatBonuses(game, attacker);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([(1, 3, false)], bonuses);
        Assert.Equal(original, attacker.Ref);
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
        Assert.True(attacker.IsTapped);
        Assert.Equal((0, 2), Pt(attacker));
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AControlChangeUsesTheNewController_AndAPendingFiringKeepsItsController(bool changesWhilePending)
    {
        using var game = CombatGame(threeSeats: true);
        var source = (Permanent)game.Place(game.Alice, Noble);
        var attacker = (Creature)game.Place(game.Bob, Memnite);
        var alicesAttacker = (Permanent)game.Place(game.Alice, Memnite);
        Attack(game, game.Bob, game.Carol, attacker);
        Attack(game, game.Alice, game.Carol, alicesAttacker);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        if (changesWhilePending)
        {
            game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                var firing = Assert.Single(game.Services.Stack.GetAll(), IsExalted);
                Assert.Same(game.Bob, firing.Controller);
                game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
                Assert.Same(game.Carol, source.Controller);
                Assert.Same(game.Bob, firing.Controller);
                return PriorityAction.Pass;
            });
        }
        var controllers = new List<Player>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (IsExalted(e.Ability)) controllers.Add(e.Ability.Controller);
        });

        await game.RunTurnAsync(game.Bob, turn: 2);
        await game.RunTurnAsync(game.Alice, turn: 3);

        Assert.Same(game.Bob, Assert.Single(controllers));
        Assert.Same(changesWhilePending ? game.Carol : game.Bob, source.Controller);
        Assert.Equal(17, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task GeistAttackedAloneEvenAfterItsAngelEntersAttacking()
    {
        using var game = CombatGame();
        game.Place(game.Alice, Noble);
        var geist = (Creature)game.Place(game.Alice, "Geist of Saint Traft");
        Attack(game, game.Alice, game.Bob, geist);
        var attackersWhenExaltedResolves = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (IsExalted(e.StackObject)) attackersWhenExaltedResolves = game.Game.Combat!.Attacks.Count;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, attackersWhenExaltedResolves);
        Assert.Equal(13, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CombatCelebrantStartsAFreshDeclaration_BonusesLastAcrossBothCombats(bool aloneBothTimes)
    {
        using var game = CombatGame();
        game.Place(game.Alice, Noble);
        var celebrant = (Creature)game.Place(game.Alice, "Combat Celebrant");
        var memnite = (Creature)game.Place(game.Alice, Memnite);
        var attacker = aloneBothTimes ? celebrant : memnite;
        var script = game.Script(game.Alice);
        Attack(game, game.Alice, game.Bob, aloneBothTimes ? [celebrant] : [celebrant, memnite]);
        script.QueueYesNo(true);
        Attack(game, game.Alice, game.Bob, attacker);
        if (aloneBothTimes)
        {
            // Celebrant untaps only the other creatures. Act of Heroism untaps it for combat two.
            var untap = game.Place(game.Alice, "Act of Heroism", ZoneType.Hand);
            script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => PriorityAction.Pass);
            CastAt(game, game.Alice, StepStateType.BeginningOfCombat, untap, "CW", celebrant);
        }
        var bonuses = RecordCombatBonuses(game, attacker);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(aloneBothTimes ? [(5, 2, true), (8, 5, true)] : new[] { (2, 2, true) }, bonuses);
        Assert.Equal(aloneBothTimes ? 7 : 13, game.Bob.LifeTotal);
        Assert.Equal(aloneBothTimes ? (4, 1) : (1, 1), Pt(attacker));
    }

    private static List<(int, int, bool)> RecordCombatBonuses(TestGame game, Creature attacker)
    {
        var bonuses = new List<(int, int, bool)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (IsExalted(e.StackObject)) bonuses.Add((attacker.Power, attacker.Toughness, attacker.IsAttacking()));
        });
        return bonuses;
    }

    private static void Attack(TestGame game, Player player, Player defender, params Permanent[] creatures) =>
        game.Script(player).QueueAttackers(new CombatPlan(creatures.Select(c => new AttackerDeclaration(c, defender)).ToArray()));

    private static TestGame CombatGame(bool threeSeats = false)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        return new TestGame(seat, seat, threeSeats ? seat : null);
    }

    private static void CastAt(TestGame game, Player player, StepStateType step, Card spell, string mana, Permanent target)
    {
        game.Script(player).QueueTargets([target]);
        game.Script(player).QueuePriorityAt(step, _ =>
        {
            game.AddMana(player, mana);
            return new PriorityAction.CastSpell(spell, []);
        });
    }
}
