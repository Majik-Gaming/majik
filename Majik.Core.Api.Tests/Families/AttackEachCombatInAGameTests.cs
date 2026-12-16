using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Bot;
using Majik.Bot.Combat;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackEachCombatInAGameTests
{
    internal static AttackRequest Request(TestGame game, Player active) => new(active,
        CombatDeclarationRules.EligibleAttackers(active, game.Players, game.Services.Effects), game.Players,
        game.Services.Effects, game.Services.AttackRestrictions);

    internal static CombatPlan Attack(Permanent card, object defender) => new([new(card, defender)]);

    internal static void Required(AttackRequest request, Permanent card, object defender)
    {
        Assert.NotNull(request.Check(CombatPlan.None));
        Assert.Null(request.Check(Attack(card, defender)));
        Assert.Equal(new AttackerDeclaration(card, defender), Assert.Single(request.Repair(CombatPlan.None).Attackers));
    }

    [Fact]
    public void OnlyTheRequiredUntappedCreaturesMustBeDeclared()
    {
        using var game = new TestGame();
        var table = NodePilot.Table.Of(game);
        var goblin = table.Put("Crazed Goblin");
        var bears = table.Put("Grizzly Bears");
        var cyclops = table.Put("Bloodrock Cyclops");
        cyclops.Tap();

        var request = Request(game, game.Alice);
        Required(request, goblin, game.Bob);
        Assert.NotNull(request.Check(Attack(bears, game.Bob)));
        Assert.Null(request.Check(new CombatPlan([new(goblin, game.Bob), new(bears, game.Bob)])));
        Assert.NotNull(request.Check(new CombatPlan([new(goblin, game.Bob), new(goblin, game.Bob)])));
        Assert.DoesNotContain(cyclops, request.Eligible);
        Assert.False(goblin.IsTapped);

        cyclops.Untap();
        request = Request(game, game.Alice);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(Attack(goblin, game.Bob)));
        Assert.Equal(2, request.Repair(CombatPlan.None).Attackers.Count);
    }

    [Fact]
    public async Task EligibilityAndLayerSixAreReadAtEachDeclaration()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var cyclops = (Permanent)await game.EnterAsync(game.Alice, "Bloodrock Cyclops");
        var effects = game.Services.Effects;
        var request = Request(game, game.Alice);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.NotNull(request.Check(Attack(cyclops, game.Bob)));

        var dasher = (Permanent)await game.EnterAsync(game.Alice, "Valley Dasher");
        Required(Request(game, game.Alice), dasher, game.Bob);
        game.Leave(dasher, ZoneType.Exile);
        game.Script(game.Alice).QueueAttackers(Attack(cyclops, game.Bob));
        await game.RunTurnAsync(game.Alice);
        if (cyclops.IsTapped) cyclops.Untap();
        Required(Request(game, game.Alice), cyclops, game.Bob);

        foreach (var ban in new[] { AbilityEffects.Grant(cyclops, "Defender"),
                     RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, cyclops, game.Alice) })
        {
            effects.Register(ban);
            request = Request(game, game.Alice);
            Assert.Null(request.Check(CombatPlan.None));
            Assert.NotNull(request.Check(Attack(cyclops, game.Bob)));
            effects.Unregister(ban);
            Required(Request(game, game.Alice), cyclops, game.Bob);
        }

        var suppressed = AbilityEffects.LoseAll(cyclops);
        effects.Register(suppressed);
        request = Request(game, game.Alice);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Null(request.Check(Attack(cyclops, game.Bob)));
        effects.Unregister(suppressed);
        Required(Request(game, game.Alice), cyclops, game.Bob);
    }

    [Fact]
    public void ADefenderCanBeChosenFreelyAndPaymentIsVoluntary()
    {
        using var game = NodePilot.Table.New(Variant.ThreeSeats);
        var goblin = NodePilot.Table.Of(game).Put("Crazed Goblin");
        Assert.Equal(0, Request(game, game.Alice).RequirementsToObey);
        game.SetTurn(game.Carol);
        var request = Request(game, game.Carol);
        Assert.Equal(1, request.RequirementsToObey);
        foreach (var defender in new[] { game.Alice, game.Bob })
        {
            Assert.Equal(1, request.RequirementsObeyed(goblin, defender));
            Assert.Null(request.Check(Attack(goblin, defender)));
        }

        var registry = game.Services.AttackRestrictions;
        game.Place(game.Alice, "Island");
        var ban = RuleEffects.ForbidsAttackThisTurn(goblin, AttackedKinds.Player,
            ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island))));
        game.Services.Effects.Register(ban);
        Required(Request(game, game.Carol), goblin, game.Bob);
        Assert.NotNull(Request(game, game.Carol).Check(Attack(goblin, game.Alice)));
        game.Services.Effects.Unregister(ban);

        var aliceTax = PayPerAttackerRestriction.FlatMana(game.Alice, ManaCost.Parse("{1}"));
        registry.Register(aliceTax);
        registry.Register(PayPerAttackerRestriction.FlatMana(game.Bob, ManaCost.Parse("{1}")));
        request = Request(game, game.Carol);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.NotNull(request.Check(Attack(goblin, game.Bob)));
        game.AddMana(game.Carol, "{1}");
        Assert.Empty(request.Repair(CombatPlan.None).Attackers);
        Assert.Null(request.Check(Attack(goblin, game.Bob)));
        Assert.False(goblin.IsTapped);
        registry.Unregister(aliceTax);
        Required(Request(game, game.Carol), goblin, game.Alice);
    }

    [Fact]
    public async Task ThePrintedRequirementAddsOneToEveryDefenderAlongsideGoad()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var goblin = Table.Of(game).Put("Crazed Goblin");
        game.SetTurn(game.Carol);
        var walker = game.Place(game.Alice, new Planeswalker("Walker", "{1}", 3));
        var battle = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        var request = Request(game, game.Carol);
        foreach (var defender in new object[] { game.Alice, game.Bob, walker, battle })
        {
            Assert.Equal(1, request.RequirementsObeyed(goblin, defender));
            Assert.Null(request.Check(Attack(goblin, defender)));
        }

        Assert.True(game.Game.Goad(game.Bob, goblin));
        request = Request(game, game.Carol);
        Assert.Equal(3, request.RequirementsToObey);
        Assert.Equal(2, request.RequirementsObeyed(goblin, game.Bob));
        Assert.Equal(3, request.RequirementsObeyed(goblin, game.Alice));
        Required(request, goblin, game.Alice);
    }

    [Fact]
    public async Task ChoosingToPayTheTaxCommitsOneAttackAndOnePayment()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var goblin = Table.Of(game).Put("Crazed Goblin");
        var land = (Permanent)game.Place(game.Alice, "Mountain");
        game.Services.AttackRestrictions.Register(PayPerAttackerRestriction.FlatMana(game.Bob, ManaCost.Parse("{1}")));
        var request = Request(game, game.Alice);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Empty(request.Repair(CombatPlan.None).Attackers);
        Assert.False(land.IsTapped);

        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(Attack(goblin, game.Bob));
        game.Script(game.Alice).QueueYesNo(true);
        await game.RunTurnAsync(game.Alice);
        Assert.Same(goblin, Assert.Single(attacks).Attacker);
        Assert.True(land.IsTapped);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task TheAttackRequirementLeavesBlockingOptional()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var goblin = (Permanent)game.Place(game.Bob, "Crazed Goblin");
        var bears = Table.Of(game).Put("Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(Attack(bears, game.Bob));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, goblin.Zone);
        Assert.False(goblin.IsTapped);
    }

    [Fact]
    public void ACopyKeepsPrintedAbilitiesAndAForkCanSuppressItsOwnObject()
    {
        using var game = new TestGame();
        var original = NodePilot.Table.Of(game).Put("Crazed Goblin");
        var copy = TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();
        copy.ClearSummoningSickness();
        Required(Request(game, game.Bob), copy, game.Alice);

        var vanilla = NodePilot.Table.Of(game).Put("Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(vanilla, "AttacksEachCombat"));
        var vanillaCopy = TokenFactory.CreateCopies(vanilla, game.Bob, 1, game.Services.Zones).Single();
        vanillaCopy.ClearSummoningSickness();
        Assert.False(CombatAbilities.MustAttackEachCombat(vanillaCopy));

        var fork = GameStateCloner.Clone(game.Players);
        var forked = Assert.IsAssignableFrom<Permanent>(fork.CardMap[original.InstanceId]);
        Assert.NotSame(original, forked);
        Assert.True(CombatAbilities.MustAttackEachCombat(forked));
        forked.ActiveEffects!.Register(AbilityEffects.LoseAll(forked));
        Assert.False(CombatAbilities.MustAttackEachCombat(forked));
        Assert.True(CombatAbilities.MustAttackEachCombat(original));
        Required(Request(game, game.Bob), copy, game.Alice);
    }

    [Fact]
    public void ACreatureThatChangesControllerMustQualifyAgain()
    {
        using var game = NodePilot.Table.New(Variant.ControlChange);
        var table = NodePilot.Table.Of(game);
        var goblin = table.Stage("Crazed Goblin");
        goblin.ClearSummoningSickness();
        Required(Request(game, game.Bob), goblin, game.Alice);
        table.TakeNow(goblin);
        Assert.Same(game.Bob, goblin.Owner);
        Assert.Same(game.Alice, goblin.Controller);
        Assert.Equal(0, Request(game, game.Bob).RequirementsToObey);
        Assert.Equal(0, Request(game, game.Alice).RequirementsToObey);
        game.Services.Effects.Register(AbilityEffects.Grant(goblin, "Haste"));
        Required(Request(game, game.Alice), goblin, game.Bob);
    }

    [Fact]
    public void ACreatureThatLeavesHasNoRequirementUntilItsNewObjectQualifies()
    {
        using var game = new TestGame();
        var goblin = NodePilot.Table.Of(game).Put("Crazed Goblin");
        Required(Request(game, game.Alice), goblin, game.Bob);
        var oldObject = goblin.Ref;
        game.Leave(goblin, ZoneType.Exile);
        Assert.Null(Request(game, game.Alice).Check(CombatPlan.None));
        game.Services.Zones.MoveCard(goblin, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(oldObject, goblin.Ref);
        Assert.Null(Request(game, game.Alice).Check(CombatPlan.None));
        Assert.NotNull(Request(game, game.Alice).Check(Attack(goblin, game.Bob)));
        goblin.ClearSummoningSickness();
        Required(Request(game, game.Alice), goblin, game.Bob);
    }

    [Fact]
    public async Task SimultaneousDepartureUsesTheFinalZonesAfterReplacementOrdering()
    {
        using var game = new TestGame();
        var goblin = Table.Of(game).Put("Crazed Goblin");
        var cyclops = Table.Of(game).Put("Bloodrock Cyclops");
        var once = new ExileOnDeparture(goblin);
        game.Services.Replacements.Register<ZoneMoveIntent>(once);
        game.Place(game.Bob, "Rest in Peace");
        var request = Request(game, game.Alice);
        Assert.Equal(2, request.RequirementsToObey);
        Assert.NotNull(request.Check(CombatPlan.None));
        Assert.Equal(2, request.Repair(CombatPlan.None).Attackers.Count);
        Assert.Equal(0, once.TimesApplied);

        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueReplacementOrder(0);
        await game.Services.Zones.MoveCardsToAsync([new(goblin, ZoneType.Graveyard), new(cyclops, ZoneType.Graveyard)],
            new ResolutionContext(game.Alice, null, game.Context(), []));
        Assert.Single(log.Entries, entry => entry.Decision.Context.Reason == DecisionReason.ReplacementOrder);
        Assert.Equal(1, once.TimesApplied);
        Assert.DoesNotContain(once, game.Services.Replacements.Registered<ZoneMoveIntent>());
        Assert.Equal(ZoneType.Exile, goblin.Zone);
        Assert.Equal(ZoneType.Exile, cyclops.Zone);
        Assert.Null(Request(game, game.Alice).Check(CombatPlan.None));
    }

    private sealed class ExileOnDeparture(Permanent card) : IReplacementEffect<ZoneMoveIntent>
    {
        public int TimesApplied { get; private set; }
        public bool OneShot => true;
        public object Tag => this;

        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            ReferenceEquals(intent.Card, card) && intent is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard };

        public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent with { ToZone = ZoneType.Exile };

        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
        {
            TimesApplied++;
            return Preview(intent, history);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlChangeOrBlinkRemovesAnAttackerAfterLayerChangesLeaveItAttacking(bool blink)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var goblin = Table.Of(game).Put("Crazed Goblin");
        var script = game.Script(game.Alice);
        script.QueueAttackers(Attack(goblin, game.Bob));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var combat = game.Game.Combat!;
            var effects = game.Services.Effects;
            effects.Register(AbilityEffects.LoseAll(goblin));
            effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, goblin, game.Alice));
            Assert.True(goblin.IsTapped);
            Assert.True(combat.IsAttacking(goblin));
            if (blink)
            {
                game.Leave(goblin, ZoneType.Exile);
                game.Services.Zones.MoveCard(goblin, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            }
            else effects.Register(ControlEffects.Gain(goblin, game.Bob));
            Assert.False(combat.IsAttacking(goblin));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotReturnsALegalPlanEvenWhenTheRequiredAttackWouldLose(string strategy)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var goblin = table.Put("Crazed Goblin");
        table.Put("Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        game.Place(game.Bob, "Hill Giant");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 5927));
        var request = Request(game, game.Alice);
        var plan = await bot.DeclareAttackersAsync(game.Context().Declaring(request), request.Eligible);
        Assert.Null(request.Check(plan));
        Assert.Single(plan.Attackers, attack => ReferenceEquals(attack.Attacker, goblin));
        Assert.Same(goblin, Assert.Single(request.Repair(CombatPlan.None).Attackers).Attacker);

        game.Services.AttackRestrictions.Register(PayPerAttackerRestriction.FlatMana(game.Bob, ManaCost.Parse("{1}")));
        request = Request(game, game.Alice);
        var taxed = await bot.DeclareAttackersAsync(game.Context().Declaring(request), request.Eligible);
        Assert.Null(request.Check(taxed));
        Assert.Empty(taxed.Attackers);
    }

    [Fact]
    public async Task TheTableBotAndAnEmptyStrategyPlanUseTheRemainingLegalDefender()
    {
        using var game = Table.New(Variant.ThreeSeats, deck: ScenarioKit.Library);
        var goblin = Table.Of(game).Put("Crazed Goblin");
        game.SetTurn(game.Carol);
        Assert.True(game.Game.Goad(game.Bob, goblin));
        game.Place(game.Alice, "Island");
        game.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(goblin, AttackedKinds.Player,
            ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island)))));
        var request = Request(game, game.Carol);
        var context = game.Context(game.Carol).Declaring(request);
        var bot = new BotPlayerAgent(game.Carol, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 5927));
        var plan = await bot.DeclareAttackersAsync(context, request.Eligible);
        foreach (var candidate in new[] { plan, LegalAttacks.Ensure(context, CombatPlan.None) })
        {
            Assert.Null(request.Check(candidate));
            Assert.Equal(new AttackerDeclaration(goblin, game.Bob), Assert.Single(candidate.Attackers));
        }
    }
}
