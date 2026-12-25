using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What changes around an attack rule and what doesn't (#6278): requirements, costs, control, protectors, effects that
/// end, players who leave, and changes after attackers are declared (CR 506.4a, 508.1c-d, 508.1g, 508.5, 702.3b, 800.4a).</summary>
public sealed class AttackRuleDeparturesInAGameTests
{
    private static readonly ObjectFilter HasIsland = ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island));
    private static readonly ObjectFilter NeedsIsland = !ObjectFilter.For(PlayerRef.DefendingPlayer, HasIsland);

    private static void Restrict(Permanent creature, ObjectFilter? when = null) =>
        RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, when ?? NeedsIsland)
            .Materialize(new FrameBuildContext(creature, 0, creature.ActiveEffects!));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static AttackRequest Request(Player attacker)
    {
        var game = attacker.Game!;
        var effects = game.Services.Effects;
        return new(attacker, CombatDeclarationRules.EligibleAttackers(attacker, game.Players, effects), game.Players,
            effects, game.Services.AttackRestrictions);
    }

    private static CombatPlan Attack(Permanent creature, object defender) => new([new(creature, defender)]);

    // CR 508.1c-d, 514.2 — the rule about one defender and "can't attack this turn" are both restrictions: a creature that must
    // attack goes to the defender left, stays home while the second applies, and must attack again next turn.
    [Fact]
    public async Task AMustAttackCreatureObeysBothKindsOfRestrictionAtThreeSeats()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var juggernaut = Put(game, game.Alice, "Juggernaut");
        Restrict(juggernaut);
        game.Place(game.Carol, "Island");

        var request = Request(game.Alice);
        Assert.Equal([game.Carol], request.DefendersFor(juggernaut));
        Assert.Equal(1, request.RequirementsToObey);
        Assert.Contains("508.1d", request.Check(CombatPlan.None));
        Assert.Contains("508.1c", request.Check(Attack(juggernaut, game.Bob)));
        Assert.Null(request.Check(Attack(juggernaut, game.Carol)));
        Assert.Equal(Attack(juggernaut, game.Carol).Attackers, request.Repair(CombatPlan.None).Attackers);

        game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, juggernaut));
        var stopped = Request(game.Alice);
        Assert.Empty(stopped.Eligible);
        Assert.Null(stopped.Check(CombatPlan.None));
        Assert.Contains("508.1", stopped.Check(Attack(juggernaut, game.Carol)));

        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        Assert.Empty(attacks);
        Assert.Equal([game.Carol], Request(game.Alice).DefendersFor(juggernaut));
        Assert.Equal(1, Request(game.Alice).RequirementsToObey);
    }

    // CR 508.1c-d, 604.1, 611.3a — a static "creatures can't attack" of another permanent and the rule about one defender are read
    // by the same judge: each stops the attack by itself, and the one that stays still applies when the other ends.
    [Fact]
    public void AGroupThatCantAttackAndTheRuleAboutOneDefenderBothApply()
    {
        using var game = new TestGame(carol: new());
        var juggernaut = Put(game, game.Alice, "Juggernaut");
        var giant = Put(game, game.Alice, "Hill Giant");
        Restrict(juggernaut);
        game.Place(game.Carol, "Island");
        var source = Put(game, game.Bob, "Wall of Stone");
        RuleEffects.StaticCombatRestrictions(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.OpponentControls & ObjectFilter.PowerAtLeast(5)),
                CombatRestriction.CannotAttack)
            .Materialize(new FrameBuildContext(source, 0, game.Services.Effects));

        var stopped = Request(game.Alice);
        Assert.Equal([giant], stopped.Eligible);
        Assert.Equal(0, stopped.RequirementsToObey);
        Assert.Null(stopped.Check(CombatPlan.None));
        Assert.NotNull(stopped.Check(Attack(juggernaut, game.Carol)));
        Assert.Empty(stopped.Repair(Attack(juggernaut, game.Carol)).Attackers);

        game.Leave(source, ZoneType.Graveyard);
        var freed = Request(game.Alice);
        Assert.Equal([game.Carol], freed.DefendersFor(juggernaut));
        Assert.Equal(1, freed.RequirementsToObey);
        Assert.NotNull(freed.Check(CombatPlan.None));
        Assert.NotNull(freed.Check(Attack(juggernaut, game.Bob)));
        Assert.Null(freed.Check(Attack(juggernaut, game.Carol)));
    }

    // CR 506.5, 508.1c-d — "can't attack alone" beside the rule: a companion with no legal defender is no companion.
    [Fact]
    public void ACreatureThatCantAttackAloneNeedsACompanionWithALegalDefender()
    {
        using var game = new TestGame(carol: new());
        var lone = Put(game, game.Alice, "Juggernaut");
        lone.AddAbility(new KeywordAbility(CombatDeclarationRules.CantAttackAloneKeyword, lone, game.Alice));
        var companion = Put(game, game.Alice, "Grizzly Bears");
        Restrict(companion);

        var request = Request(game.Alice);
        Assert.Equal([lone], request.Eligible);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.NotNull(request.Check(new CombatPlan([new(lone, game.Bob), new(companion, game.Bob)])));
        Assert.Empty(request.Repair(Attack(lone, game.Bob)).Attackers);

        game.Place(game.Carol, "Island");
        request = Request(game.Alice);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(CombatPlan.None));
        var repaired = request.Repair(CombatPlan.None);
        Assert.Null(request.Check(repaired));
        Assert.Contains(new AttackerDeclaration(companion, game.Carol), repaired.Attackers);
    }

    // CR 508.1c, 508.1g-j — the rule is checked before the costs: the permanent that allows the attack may pay for it.
    [Fact]
    public async Task ThePermanentThatAllowsTheAttackMayBeSacrificedToPayItsTax()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Restrict(bears, !ObjectFilter.YouControlA(ObjectFilter.Is(CardType.Artifact)));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var wastes = game.Place(game.Alice, "Wastes");
        game.Enter(game.Bob, "Ghostly Prison");
        await game.ResolveAsync();
        Assert.Empty(Request(game.Alice).Eligible);
        var treasure = game.Place(game.Alice, TokenFactory.CreateTreasure(game.Alice));
        Assert.Equal([game.Bob], Request(game.Alice).DefendersFor(bears));
        game.Script(game.Alice).QueueAttackers(Attack(bears, game.Bob));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueManaFrom(wastes, treasure);

        await game.RunTurnAsync(game.Alice);

        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    // CR 800.4a — the only player who could be attacked concedes at the prompt: the creature has no defender, and the
    // declaration ends without an attack.
    [Fact]
    public async Task TheOnlyLegalDefenderConcedesWhileAttackersAreChosen()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var juggernaut = Put(game, game.Alice, "Juggernaut");
        Restrict(juggernaut);
        game.Place(game.Carol, "Island");
        var asked = 0;
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            asked++;
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return Attack(juggernaut, game.Carol);
        });
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(1, asked);
        Assert.True(game.Carol.HasLost);
        Assert.Empty(attacks);
        Assert.False(juggernaut.IsTapped);
    }

    // CR 800.4a, 508.1c — the only legal defender concedes while the attack tax is paid: the payment is undone and
    // nothing attacks, as the creature can't attack the player left.
    [Fact]
    public async Task TheOnlyLegalDefenderConcedesWhileTheAttackerPays()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var juggernaut = Put(game, game.Alice, "Juggernaut");
        Restrict(juggernaut);
        game.Place(game.Carol, "Island");
        game.Enter(game.Carol, "Ghostly Prison");
        await game.ResolveAsync();
        ICard[] lands = [game.Place(game.Alice, "Wastes"), game.Place(game.Alice, "Wastes")];
        var asked = 0;
        game.Script(game.Alice).QueueAttackers(Attack(juggernaut, game.Carol));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMana(request =>
        {
            asked++;
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            return request.AnswerFrom(lands);
        });
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(1, asked);
        Assert.True(game.Carol.HasLost);
        Assert.Empty(attacks);
        Assert.False(juggernaut.IsTapped);
        Assert.All(lands, land => Assert.False(((Permanent)land).IsTapped));
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Empty(Request(game.Alice).Eligible);
    }

    // CR 508.5, 310.9 — who defends is read as attackers are declared: a planeswalker under a new controller and a Siege
    // with a new protector change what may be attacked.
    [Fact]
    public async Task ANewPlaneswalkerControllerAndANewProtectorChangeTheDefenders()
    {
        using var game = new TestGame(carol: new());
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Restrict(bears);
        game.Place(game.Bob, "Island");
        var walker = Put(game, game.Carol, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var siege = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        Assert.Equal(new object[] { game.Bob, siege }, Request(game.Alice).DefendersFor(bears));

        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Bob));
        Assert.Contains(walker, Request(game.Alice).DefendersFor(bears));
        Assert.Null(Request(game.Alice).Check(Attack(bears, walker)));

        siege.BattleProtectorId = game.Alice.Id;
        Assert.DoesNotContain(siege, Request(game.Alice).DefendersFor(bears));
        siege.BattleProtectorId = game.Carol.Id;
        Assert.NotNull(Request(game.Alice).Check(Attack(bears, siege)));
        siege.BattleProtectorId = game.Bob.Id;
        Assert.Null(Request(game.Alice).Check(Attack(bears, siege)));
    }

    // CR 400.7, 604.1 — a new object has its printed rule once, and no rule of this turn.
    [Fact]
    public void ACreatureThatLeavesAndReturnsHasItsPrintedRuleOnce()
    {
        using var game = new TestGame();
        var swimmer = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Test swimmer", "{1}{G}", 2, 2)
                .WithAbility(RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, NeedsIsland)).Build(), game.Alice));
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.ForbidsAttackThisTurn(swimmer, AttackedKinds.Any, ObjectFilter.Any));
        effects.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(swimmer));
        game.Leave(swimmer, ZoneType.Exile);
        Assert.Null(effects.ForbiddenAttack(swimmer, game.Bob));
        game.Services.Zones.MoveCard(swimmer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        swimmer.ClearSummoningSickness();

        Assert.Equal(1, effects.RegisteredEffects.Count(e => DefinedEffects.RuleOf(e) is RuleChange.ForbidsAttack));
        Assert.False(effects.CanIgnoreDefender(swimmer));
        Assert.NotNull(Request(game.Alice).Check(Attack(swimmer, game.Bob)));
        game.Place(game.Bob, "Island");
        Assert.Null(Request(game.Alice).Check(Attack(swimmer, game.Bob)));
    }

    // CR 101.2, 702.3b — each restriction and each permission stands on its own.
    [Fact]
    public void WhenOneOfTwoRulesEndsTheOtherStays()
    {
        using var game = new TestGame(carol: new());
        var wall = Put(game, game.Alice, "Wall of Stone");
        var effects = game.Services.Effects;
        RuleEffects.StaticAttacksAsThoughNoDefender(Selector.SourceMatching(HasIsland))
            .Materialize(new FrameBuildContext(wall, 0, effects));
        var island = game.Place(game.Alice, "Island");
        var thisTurn = RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall);
        effects.Register(thisTurn);
        game.Leave(island, ZoneType.Graveyard);
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        game.Place(game.Alice, "Island");
        effects.Unregister(thisTurn);
        Assert.False(BlockLegality.DefenderStopsAttack(wall));

        Restrict(wall);
        game.Place(game.Bob, "Island");
        var pacified = RuleEffects.Cant(CombatRestriction.CannotAttack, wall);
        effects.Register(pacified);
        Assert.Empty(Request(game.Alice).Eligible);
        effects.Unregister(pacified);
        Assert.Equal([game.Bob], Request(game.Alice).DefendersFor(wall));
        var notPlayers = RuleEffects.ForbidsAttackThisTurn(wall, AttackedKinds.Player, ObjectFilter.Any);
        effects.Register(notPlayers);
        Assert.Empty(Request(game.Alice).Eligible);
        var walker = Put(game, game.Bob, "Jace Beleren");
        Put(game, game.Carol, "Jace Beleren");
        Assert.Equal([walker], Request(game.Alice).DefendersFor(wall));
        effects.ExpireEndOfTurn();
        Assert.Equal(new object[] { game.Bob, walker }, Request(game.Alice).DefendersFor(wall));
    }

    // CR 734.1 — a payment that is undone puts back what ended while it was made: the rule and the permission apply again, once.
    [Fact]
    public void ARuleThatEndedInAPaymentThatIsUndoneAppliesAgain()
    {
        using var game = new TestGame();
        var wall = Put(game, game.Alice, "Wall of Stone");
        var effects = game.Services.Effects;
        var permission = RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall);
        var rule = RuleEffects.ForbidsAttackThisTurn(wall, AttackedKinds.Any, NeedsIsland);
        effects.Register(permission);
        effects.Register(rule);
        effects.Unregister(permission);
        effects.Unregister(rule);
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        Assert.Null(effects.ForbiddenAttack(wall, game.Bob));

        for (var i = 0; i < 2; i++)
        {
            effects.Resume(permission);
            effects.Resume(rule);
        }

        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        Assert.Same(rule, effects.ForbiddenAttack(wall, game.Bob));
        effects.ExpireEndOfTurn();
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        Assert.Null(effects.ForbiddenAttack(wall, game.Bob));
    }

    // CR 303.4, 613.1f, 702.3b — "enchanted creature has defender" stops the attack while the Aura is attached. A permission lifts
    // it and is lost with the abilities; defender given after that stops the attack again.
    [Fact]
    public void DefenderFromAnAuraStopsTheAttackUnlessAPermissionApplies()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var other = Put(game, game.Alice, "Hill Giant");
        var aura = (Permanent)game.Enter(game.Bob, "Rancor");
        game.Services.Effects.Register(PtEffects.AttachedBoost(aura, grantedKeywords: ["Defender"], layer: Layer.Abilities));
        aura.AttachTo(bears);
        Assert.True(CombatAbilities.HasDefender(bears));
        Assert.Equal([other], Request(game.Alice).Eligible);
        aura.AttachTo(other);
        Assert.Equal([bears], Request(game.Alice).Eligible);
        aura.AttachTo(bears);

        RuleEffects.StaticAttacksAsThoughNoDefender(Selector.Source).Materialize(new FrameBuildContext(bears, 0, game.Services.Effects));
        Assert.Null(Request(game.Alice).Check(Attack(bears, game.Bob)));
        var loss = AbilityEffects.LoseAll(bears);
        game.Services.Effects.Register(loss);
        Assert.False(CombatAbilities.HasDefender(bears));
        Assert.Null(Request(game.Alice).Check(Attack(bears, game.Bob)));
        game.Services.Effects.Register(AbilityEffects.Grant(bears, "Defender"));
        Assert.True(BlockLegality.DefenderStopsAttack(bears));
        Assert.Equal([other], Request(game.Alice).Eligible);
    }

    // CR 506.4a — once declared, a creature that gains defender, loses its permission or loses its defender's Island stays in.
    [Fact]
    public async Task AnAttackingCreatureThatGainsDefenderStaysInCombat()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var wall = Put(game, game.Alice, "Nivix Cyclops");
        var effects = game.Services.Effects;
        var permission = RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall);
        effects.Register(permission);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bears, game.Bob), new(wall, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            effects.Register(AbilityEffects.GrantUntilEndOfTurn(bears, "Defender"));
            effects.Unregister(permission);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(17, game.Bob.LifeTotal);
    }

    // CR 514.2, 702.3b — Nivix Cyclops: a spell cast before combat lets it attack that turn only, in the game and in a fork.
    [Fact]
    public async Task NivixCyclopsMayAttackUntilCleanupOnly()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck);
        var cyclops = Put(game, game.Alice, "Nivix Cyclops");
        Assert.Empty(Request(game.Alice).Eligible);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Bob));
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.True(CombatAbilities.HasDefender(cyclops));
        Assert.Equal([cyclops], Request(game.Alice).Eligible);

        var fork = GameStateCloner.Clone(game.Players);
        var forked = (Permanent)fork.CardMap[cyclops.InstanceId];
        Assert.False(BlockLegality.DefenderStopsAttack(forked));
        fork.Effects!.ExpireEndOfTurn();
        Assert.True(BlockLegality.DefenderStopsAttack(forked));

        var asked = new List<int>();
        for (var turn = 0; turn < 2; turn++)
            game.Script(game.Alice).QueueAttackers(eligible =>
            {
                asked.Add(eligible.Count);
                return Attack(cyclops, game.Bob);
            });
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 4);

        Assert.Equal([1], asked);
        Assert.Equal(13, game.Bob.LifeTotal);
        Assert.True(BlockLegality.DefenderStopsAttack(cyclops));
    }

    // CR 109.5, 613.1b — control changes in the turn: "you" is the creature's new controller, and a fork reads its own board.
    [Fact]
    public void TheRuleReadsItsNewControllerAndAForkReadsItsOwnBoard()
    {
        using var game = new TestGame(carol: new());
        var mine = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Test raider", "{1}{G}", 2, 2)
                .WithAbility(RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,
                    !(HasIsland & ObjectFilter.For(PlayerRef.DefendingPlayer, HasIsland)))).Build(), game.Alice));
        game.Place(game.Alice, "Island");
        var island = game.Place(game.Bob, "Island");
        Assert.Equal([game.Bob], Request(game.Alice).DefendersFor(mine));

        var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(1), _ => new DeterministicBotAgent(),
            cardRepo: game.Services.Cards);
        var forked = (Permanent)fork.State.CardMap[mine.InstanceId];
        var forkAlice = fork.State.PlayerFor(game.Alice);
        Assert.Equal([fork.State.PlayerFor(game.Bob)], Request(forkAlice).DefendersFor(forked));
        fork.Game.Services.Zones.MoveCard(fork.State.CardMap[island.InstanceId], ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Empty(Request(forkAlice).Eligible);
        Assert.Equal([game.Bob], Request(game.Alice).DefendersFor(mine));

        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Carol));
        mine.ClearSummoningSickness();
        Assert.Empty(Request(game.Carol).Eligible);
        game.Place(game.Carol, "Island");
        Assert.Equal(new object[] { game.Alice, game.Bob }, Request(game.Carol).DefendersFor(mine));
    }
}
