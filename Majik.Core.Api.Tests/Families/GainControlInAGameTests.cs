using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class GainControlInAGameTests
{
    [Theory]
    [InlineData("Mountain", CardType.Land)]
    [InlineData("Rancor", CardType.Enchantment, true)]
    [InlineData("Bonesplitter", CardType.Artifact, true)]
    [InlineData("Jace Beleren", CardType.Planeswalker)]
    [InlineData("Invasion of Gobakhan // Lightshield Array", CardType.Battle)]
    public async Task ZealousConscriptsBorrowsAnyPermanent(string name, CardType type, bool attached = false)
    {
        using var game = new TestGame();
        var target = (Permanent)(type is CardType.Planeswalker or CardType.Battle
            ? await game.EnterAsync(game.Bob, name) : game.Place(game.Bob, name));
        var host = attached ? (Permanent)game.Place(game.Bob, "Grizzly Bears") : null;
        if (host is not null) target.AttachTo(host);
        Assert.True(target.HasType(type));
        Assert.False(target.IsEffectivelyCreature());
        target.Tap();

        var script = game.Script(game.Alice);
        script.OtherTargets = request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            return [target];
        };
        await game.EnterAsync(game.Alice, "Zealous Conscripts");
        await game.ResolveAsync();

        Assert.Same(game.Alice, target.Controller);
        Assert.False(target.IsTapped);
        Assert.True(target.HasEffectiveKeyword("Haste"));
        Assert.Same(host, target.AttachedTo);
        if (host is not null) Assert.Same(game.Bob, host.Controller);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Bob, target.Controller);
        Assert.False(target.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenVehicleCanBeCrewedAndAttackBeforeControlExpires(bool fourSeats)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Mountain"]);
        using var game = new TestGame(seat, seat, fourSeats ? seat : null, dave: fourSeats ? seat : null);
        var conscripts = game.Place(game.Alice, "Zealous Conscripts", ZoneType.Hand);
        var vehicle = (Permanent)game.Place(game.Bob, "Smuggler's Copter");
        var crew = vehicle.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "Crew 1");
        game.Place(game.Alice, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            vehicle.Tap();
            game.AddMana(game.Alice, "4R");
            return new PriorityAction.CastSpell(conscripts, []);
        });
        script.QueueTargets([vehicle]);
        script.QueueYesNo(false); // Decline the Copter's attack trigger.
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            vehicle.Controller.Should().BeSameAs(game.Alice);
            vehicle.IsTapped.Should().BeFalse();
            vehicle.IsEffectivelyCreature().Should().BeFalse();
            return new PriorityAction.ActivateAbility(crew, []);
        });
        IReadOnlyList<Permanent> offered = [];
        script.QueueAttackers(eligible =>
        {
            offered = [.. eligible];
            return eligible.Contains(vehicle)
                ? new CombatPlan([new AttackerDeclaration(vehicle, game.Bob)])
                : CombatPlan.None;
        });

        var startingLife = game.Bob.LifeTotal;
        await game.RunTurnAsync(game.Alice, turn: 2);

        offered.Should().Contain(vehicle, "CR 611.2c and 702.10b: the noncreature permanent already received haste");
        game.Bob.LifeTotal.Should().Be(startingLife - 3);
        vehicle.Controller.Should().BeSameAs(game.Bob, "CR 514.2");
        vehicle.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ThePrintedDurationDeterminesWhatHappensWhenTheSourceChangesHands(bool whileControlled,
        bool leavesBeforeResolution)
    {
        var words = "gain control of target creature for as long as " + (whileControlled
            ? "you control this creature" : "this creature remains on the battlefield");
        var host = TriggeredLineFamily.Host("this creature");
        var grammar = Grammar.Engine.Start(host);
        var gain = GainControlRow.ReadControl(new Phrase(words, host), grammar);
        Assert.NotNull(gain);
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), gain, Seq.Of(grammar.Targets[0]));

        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var opponent = game.Bob;
        var third = game.Players[2];
        var target = (Permanent)game.Place(opponent, "Grizzly Bears");
        var source = (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Keeper", "", 1, 1).WithAbility(frame).Build(), you);
        game.Script(you).QueueTargets([target]);
        game.Enter(you, source);
        if (leavesBeforeResolution) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        if (leavesBeforeResolution)
        {
            Assert.Same(opponent, target.Controller);
            return;
        }

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(you, target.Controller);
        source.ChangeController(third);
        Assert.Same(whileControlled ? opponent : you, target.Controller);
        source.ChangeController(you);
        Assert.Same(whileControlled ? opponent : you, target.Controller);
        game.Leave(source, ZoneType.Exile);
        Assert.Same(opponent, target.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MindFlayerGrantsNoControlIfItChangedHandsBeforeResolution(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using var scope = game.Game.EnterScope();
        var flayer = (Permanent)game.Game.CreateCard(game.Alice, "Mind Flayer");
        game.Script(game.Alice).QueueTargets([target]);
        game.Enter(game.Alice, flayer);
        flayer.ChangeController(game.Players[^1]);

        await game.ResolveAsync();

        Assert.Same(game.Bob, target.Controller);
        flayer.ChangeController(game.Alice);
        Assert.Same(game.Bob, target.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopiedActivationAndTheOriginalOverlaySowersGrantWithoutMovingAttachments(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var owner = game.Bob;
        var borrower = game.Players[^1];
        var target = (Permanent)game.Place(owner, "Grizzly Bears");
        var equipment = (Permanent)game.Place(owner, "Bonesplitter");
        var aura = (Permanent)game.Place(owner, "Rancor");
        equipment.AttachTo(target);
        aura.AttachTo(target);
        game.Script(game.Alice).QueueTargets([target]);
        var sower = await game.EnterAsync(game.Alice, "Sower of Temptation");
        await game.ResolveAsync();
        Assert.Same(game.Alice, target.Controller);

        game.SetTurn(borrower, turn: 2);
        var crew = (Permanent)game.Place(borrower, "Captivating Crew");
        var ability = Assert.Single(crew.Abilities.OfType<ActivatedAbility>());
        game.AddMana(borrower, "3R");
        game.Script(borrower).QueueTargets([target]);
        Assert.True(await game.ActivateAsync(borrower, ability));
        var top = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        OntoTheStack.CopyActivation(game.Services.Stack, top, game.Alice, game.Services.EventBus);

        await game.ResolveAsync();
        Assert.Same(borrower, target.Controller);
        Assert.Equal(0, borrower.ManaPool.Total);
        target.Tap();
        var fork = PutCountersCostInAGameTests.Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var forked = (Permanent)fork.State.CardMap[target.InstanceId];
        Assert.Same(fork.State.PlayerFor(borrower), forked.Controller);
        fork.Game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(fork.State.PlayerFor(game.Alice), forked.Controller);
        Assert.Same(borrower, target.Controller);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Alice, target.Controller);
        Assert.True(target.IsTapped);
        Assert.Same(target, equipment.AttachedTo);
        Assert.Same(target, aura.AttachedTo);

        sower.ChangeController(owner);
        Assert.Same(game.Alice, target.Controller);
        game.Leave(sower, ZoneType.Exile);
        Assert.Same(owner, target.Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTargetOfEnthrallingVictorIsCheckedAtResolutionAndThenTheGrantStays(bool growsBeforeResolution)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bears]);
        await game.EnterAsync(game.Alice, "Enthralling Victor");
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        if (growsBeforeResolution) CountersService.Add(bears, CounterType.PlusOnePlusOne);
        await game.ResolveAsync();
        if (!growsBeforeResolution) CountersService.Add(bears, CounterType.PlusOnePlusOne);

        Assert.Equal(3, bears.GetEffectivePower());
        Assert.Same(growsBeforeResolution ? game.Bob : game.Alice, bears.Controller);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Bob, bears.Controller);
    }

    [Fact]
    public async Task WillbreakerTakesTheCreatureBeforeTheSpellThatTargetedItResolves()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Willbreaker");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, growth, bears));
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(game.Bob, bears.Controller);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, seat => AgentRegistry.Get(seat), game.Context(game.Alice));

        Assert.Same(game.Alice, bears.Controller);
        Assert.Equal(2, bears.GetEffectivePower());
        Assert.Equal(ZoneType.Stack, growth.Zone);
        await game.ResolveAsync();
        Assert.Equal(5, bears.GetEffectivePower());
    }

    [Fact]
    public async Task AkroanConscriptorCannotNameItselfWhenItIsTheOnlyCreature()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Akroan Conscriptor");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, growth, source));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

        Assert.Single(game.Services.Stack.GetAll());
        await game.ResolveAsync();
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.False(source.HasEffectiveKeyword("Haste"));
        Assert.Equal(6, source.GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CancellingAnActivationKeepsTheExistingGrantAndLeavesItsCostsUnpaid(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ignus = (Permanent)game.Place(game.Alice, "Smelt-Ward Ignus");
        var ability = Assert.Single(ignus.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueueTargets([target]);
        var source = await game.EnterAsync(game.Alice, "Mind Flayer");
        await game.ResolveAsync();
        Assert.Same(game.Alice, target.Controller);

        game.SetTurn(game.Alice, turn: 2);
        var lands = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Mountain")).ToArray();
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActivateAsync(game.Alice, ability));

        Assert.Same(game.Alice, target.Controller);
        Assert.Equal(ZoneType.Battlefield, ignus.Zone);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Empty(game.Services.Stack.GetAll());
        game.Leave(source, ZoneType.Exile);
        Assert.Same(game.Bob, target.Controller);
    }
}
