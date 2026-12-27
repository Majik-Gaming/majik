using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProducedManaStaysInAGameTests
{
    private const string Attack = "Whenever this creature attacks";
    private const string Chosen = ProducedManaStaysInstructionGame.Chosen;
    private const string Quartermaster = "Qo'noS Quartermaster";

    private static TestGame Table() => new(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Island", "Island"]));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackManaIsChosenOnResolutionAndOnlyItsOwnUnitStays(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Table();
        var you = game.Alice;
        var attacker = (Permanent)game.Place(you, Quartermaster);
        attacker.ClearSummoningSickness();
        game.SetTurn(you);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        var chose = false;
        script.QueueChoice(options =>
        {
            Assert.Equal(5, options.Count);
            Assert.DoesNotContain(ManaColor.Colorless, options);
            chose = true;
            return [ManaColor.Green];
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(chose);
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            game.AddMana(you, "G");
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(chose);
            Assert.Equal(new[] { ManaDuration.Step, ManaDuration.Turn }, you.ManaPool.Units.Select(unit => unit.Lasts));
            return PriorityAction.Pass;
        });
        ManaPool? main = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.PostCombatMain) main = you.ManaPool;
        });

        await game.RunTurnAsync(you);

        Assert.True(chose);
        Assert.NotNull(main);
        var unit = Assert.Single(main.Value.Units);
        Assert.Equal(ManaColor.Green, unit.Color);
        Assert.Equal(attacker.Ref, unit.Source);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyAndItsOriginalChooseIndependentlyAfterTheStolenSourceLeaves(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Table();
        var you = game.Alice;
        var source = (Permanent)game.Place(game.Bob, Quartermaster);
        source.ChangeController(you);
        source.ClearSummoningSickness();
        var origin = source.Ref;
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        script.QueueChoice(_ => [ManaColor.Blue]);
        script.QueueChoice(_ => [ManaColor.Green]);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            game.Leave(source, ZoneType.Exile);
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, you, game.Services.EventBus);
            return PriorityAction.Pass;
        });
        ManaPool main = default;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.PostCombatMain) main = you.ManaPool;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(new[] { ManaColor.Blue, ManaColor.Green }, main.Units.Select(unit => unit.Color));
        Assert.All(main.Units, unit => Assert.Equal(origin, unit.Source));
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ReplacementOutputSurvivesExtraCombatAndCanBeChosenForPayment(int seats, bool chooseLasting)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Table();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        var growth = game.Place(you, "Giant Growth", ZoneType.Hand);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        script.QueueChoice(_ => [ManaColor.Blue]);
        game.Services.Replacements.Register(new ReplaceColoredMana(you, ManaColor.Green));
        game.Services.Replacements.Register(new DoubleAddedMana(you));
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        script.QueueMana(request =>
        {
            Assert.NotNull(request.FloatingChoice);
            var units = request.FloatingChoice.Units;
            Assert.Equal(new[] { ManaDuration.Step, ManaDuration.Turn }, units.Select(unit => unit.Lasts).Order());
            if (!chooseLasting) return PaymentAnswer.Proposed;
            var lasting = Assert.Single(units, unit => unit.Lasts == ManaDuration.Turn);
            return PaymentAnswer.Of(new PaymentPlan([], [new UnitAssignment(lasting, CostSymbol.Of(ManaColor.Green))], []));
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            // Place ordinary mana alongside the replacement's output before the instant is announced.
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            you.DepositMana(ManaCost.OneOf(ManaColor.Green), default, ManaDuration.Step);
            script.QueueTargets([source]);
            return new PriorityAction.CastSpell(growth, []);
        });
        var combats = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.BeginningOfCombat) combats.Add(you.ManaPool.Green);
        });

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, growth.Zone);
        Assert.Equal(new[] { 0, chooseLasting ? 1 : 2 }, combats);
        Assert.True(you.ManaPool.IsEmpty);
    }

    // The deck holds only Swamps, so nothing but the attack's mana can pay for the green or blue symbol.
    [Theory]
    [InlineData(false, "Llanowar Elves", ManaColor.Green)]
    [InlineData(true, "Llanowar Elves", ManaColor.Green)]
    [InlineData(false, "Divination", ManaColor.Blue)]
    [InlineData(true, "Divination", ManaColor.Blue)]
    public async Task EachBotChoosesTheColorItsHandNeedsAndTheShippedBotSpendsItInTheSecondMain(
        bool shippedBot, string spell, ManaColor needed)
    {
        using var game = new TestGame(alice: new(Deck: ["Swamp", "Swamp", "Swamp", "Swamp"]), bob: new(Deck: ["Island", "Island"]));
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        for (var i = 0; i < 2; i++) game.Place(you, "Swamp");
        var card = game.Place(you, spell, ZoneType.Hand);
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());
        ManaPool? main = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.PostCombatMain) main = you.ManaPool;
        });

        await game.RunTurnAsync(you);

        Assert.NotNull(main);
        var unit = Assert.Single(main.Value.Units);
        Assert.Equal((needed, ManaDuration.Turn), (unit.Color, unit.Lasts));
        // The baseline agent counts sources only and casts nothing from floating mana, whatever made it.
        if (shippedBot) Assert.NotEqual(ZoneType.Hand, card.Zone);
    }

    // CR 500.5, 601.2h: paying automatically keeps the mana that would stay longest.
    [Theory]
    [InlineData(ManaDuration.Step, ManaDuration.Turn)]
    [InlineData(ManaDuration.Combat, ManaDuration.Turn)]
    [InlineData(ManaDuration.Step, ManaDuration.Combat)]
    public async Task AutomaticPaymentSpendsTheManaThatEmptiesFirst(ManaDuration shorter, ManaDuration longer)
    {
        foreach (var (spent, kept) in new[] { ("{R}", "{G}"), ("{G}", "{R}"), ("{R}", "{R}") })
        foreach (var keptFirst in new[] { false, true })
        {
            using var game = Table();
            var you = game.Alice;
            game.SetTurn(you);
            if (keptFirst) you.DepositMana(ManaCost.Parse(kept), default, longer);
            you.DepositMana(ManaCost.Parse(spent), default, shorter);
            if (!keptFirst) you.DepositMana(ManaCost.Parse(kept), default, longer);

            Assert.True(await game.CastAsync(you, game.Place(you, "Sol Ring", ZoneType.Hand)));

            Assert.Equal(longer, Assert.Single(you.ManaPool.Units).Lasts);
        }
    }

    // CR 602.2b: the same choice for the cost of an activated ability.
    [Fact]
    public async Task AnActivatedAbilityCanBePaidWithTheLastingMana()
    {
        using var game = Table();
        var you = game.Alice;
        var equipment = (Permanent)game.Place(you, "Bonesplitter");
        var bearer = (Permanent)game.Place(you, "Grizzly Bears");
        game.SetTurn(you);
        you.DepositMana(ManaCost.Parse("{R}"), default, ManaDuration.Turn);
        you.DepositMana(ManaCost.Parse("{G}"), default, ManaDuration.Step);
        game.Script(you).QueueMana(request =>
        {
            var lasting = Assert.Single(request.FloatingChoice!.Units, unit => unit.Lasts == ManaDuration.Turn);
            return PaymentAnswer.Of(new PaymentPlan([], [new UnitAssignment(lasting, CostSymbol.Generic)], []));
        });

        Assert.True(await game.ActivateAsync(you, equipment.Abilities.OfType<IActivatedAbility>().First(), bearer));
        await game.ResolveAsync();

        Assert.Same(bearer, equipment.AttachedTo);
        Assert.Equal(ManaDuration.Step, Assert.Single(you.ManaPool.Units).Lasts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NeitherBotTradesItsAttackerForManaItCannotSpend(bool shippedBot)
    {
        using var game = Table();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        game.Place(game.Bob, "Siege Rhino");
        game.Place(game.Bob, "Siege Rhino");
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.False(source.IsTapped);
    }

    [Theory]
    [InlineData(2, "Stifle", "U", false)]
    [InlineData(4, "Stifle", "U", false)]
    [InlineData(2, "Time Stop", "4UU", true)]
    [InlineData(4, "Time Stop", "4UU", true)]
    public async Task AnOpponentCanCounterTheAbilityOrEndTheTurnAfterItResolves(int seats, string spell, string mana, bool after)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = Table();
        var you = game.Alice;
        var opponent = game.Bob;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        var response = game.Place(opponent, spell, ZoneType.Hand);
        var colorChoices = 0;
        var yourScript = game.Script(you);
        yourScript.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, opponent)]));
        yourScript.QueueChoice(_ =>
        {
            colorChoices++;
            return [ManaColor.Green];
        });
        yourScript.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(opponent, mana);
            return PriorityAction.Pass;
        });
        var theirScript = game.Script(opponent);
        if (after) theirScript.QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        theirScript.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (!after) theirScript.QueueTargets([Assert.Single(game.Services.Stack.TargetableOnStack())]);
            else Assert.Equal(ManaDuration.Turn, Assert.Single(you.ManaPool.Units).Lasts);
            return new PriorityAction.CastSpell(response, []);
        });
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(after ? ZoneType.Exile : ZoneType.Graveyard, response.Zone);
        Assert.Equal(after ? 1 : 0, colorChoices);
        Assert.Equal(!after, steps.Any(step => step.StepType == StepStateType.PostCombatMain));
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConcedingSeatGetsNoMana(bool duringChoice)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = Table();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        if (duringChoice)
            script.QueueChoice(options =>
            {
                _ = game.Game.ConcedeWhenNextChecked(you);
                return [ManaColor.Green];
            });
        else
            script.QueuePriorityAt(StepStateType.DeclareAttackers, context =>
            {
                _ = game.Game.ConcedeWhenNextChecked(you);
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(you);

        Assert.True(you.HasLost);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("add {R}. Until end of combat, you don't lose this mana as steps end")]
    [InlineData("add {R} for each attacking creature" + ProducedManaStaysInstructionGame.Retention)]
    [InlineData("add {R} and you gain 1 life" + ProducedManaStaysInstructionGame.Retention)]
    public void TheRowLeavesOtherEffectsUnread(string words) => Assert.False(TriggerProductGame.Allowed(Attack, words));

    [Fact]
    public void AllVariantsReadAndRenderIndependentlyOfTheCardName()
    {
        foreach (var words in new ProducedManaStaysInstructionGame().Words)
        {
            var frame = TriggerProductGame.Frame(Attack, words);
            Assert.Equal($"{Attack}, {words}.", Grammar.Engine.Start().Render(NodeKind.Ability, frame));
            Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
        }
    }

    private sealed class DoubleAddedMana(Core.Players.Player player) : IReplacementEffect<ManaAddition>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(ManaAddition intent, IReadOnlyList<object> history) => intent.Player == player;
        public ManaAddition Replace(ManaAddition intent, IReadOnlyList<object> history) =>
            intent with { Mana = intent.Mana.Combine(intent.Mana) };
    }
}
