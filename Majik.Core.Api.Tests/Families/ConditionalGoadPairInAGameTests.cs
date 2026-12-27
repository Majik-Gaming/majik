using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ConditionalGoadPairInAGameTests
{
    private const string Head = "When this creature enters";
    internal const string Words = "choose target creature an opponent controls. That creature and this creature are goaded for as long as you control this creature";

    [Fact]
    public async Task EmbeddedLineRoundTripsAndWinsItsWatchedEntryProof()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Kang, Suspicious Captain")!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 1);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        Assert.Equal(printed.RecordText, family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.IsType<TriggerDef.EntersSelf>(frame.When);
        Assert.False(frame.Optional);
        Assert.Equal((1, 1), (frame.Targets[0].Min, frame.Targets[0].Max));
        Assert.Single(frame.Targets);
        Assert.Equal("conditional-goad-pair", TriggerProduct.InstructionOf(frame.Effect)?.Id);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, card.Name));
        IAbilitySourceWriter writer = family;
        Assert.Null(writer.TryWriteAbility(new TriggeredAbilityDef(new TriggerDef.AttacksSelf("Kang"),
            frame.Effect, frame.Targets), card.Name));
        Assert.Null(writer.TryWriteAbility(new TriggeredAbilityDef(frame.When,
            frame.Effect, Seq.Of(TargetSpec.CreaturePermanent)), card.Name));

        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading))
            Assert.True(await runner.Kills(reading, mutation));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void CardsWithFurtherUnprovedLinesRemainRefused(int seats)
    {
        string[] names = ["Kang, Suspicious Captain", "The War Games", "Vislor Turlough"];
        Assert.Equal(names.Length, CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats).Count);
    }

    [Theory]
    [InlineData(2, "target")]
    [InlineData(2, "source")]
    [InlineData(2, "control")]
    [InlineData(2, "regained")]
    [InlineData(4, "target")]
    [InlineData(4, "source")]
    [InlineData(4, "control")]
    [InlineData(4, "regained")]
    public async Task NoGoadStartsWhenTheTargetOrDurationFails(int seats, string interrupted)
    {
        using var game = Table(seats);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var source = await Announce(game, game.Alice, game.Alice, target);
        switch (interrupted)
        {
            case "target":
                game.Leave(target, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Bob, target);
                break;
            case "source":
                game.Leave(source, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Bob, source);
                break;
            case "control":
                source.ChangeController(game.Bob);
                break;
            case "regained":
                // CR 611.2b: the duration ended before it was first applied and did not begin again in the resolution.
                source.ChangeController(game.Bob);
                source.ChangeController(game.Alice);
                break;
        }

        // Resolve just the original firing. A blinking source may have a new one waiting.
        using (game.Game.EnterScope()) await game.Services.Resolver.ResolveTopAsync(game.Services.Stack);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(source));
        Assert.Null(game.Game.GoaderIdsInTurnOrder((Permanent)target));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothDurationsCoexistAndEndIndependently(int seats, bool untapFirst)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.True(game.Game.Goad(game.Alice, target));
        var other = seats == 4 ? game.Carol : game.Bob;
        Assert.True(game.Game.Goad(other, target));
        var source = await Announce(game, game.Alice, game.Alice, target);
        Assert.True(game.Game.Goad(game.Alice, source));
        await game.ResolveAsync();

        if (seats == 4) target.ChangeController(game.Players[^1]);
        if (untapFirst)
        {
            game.Game.ExpireGoads(game.Alice);
            Assert.True(game.Game.IsGoadedBy(game.Alice, source));
            Assert.True(game.Game.IsGoadedBy(game.Alice, target));
        }
        source.ChangeController(game.Bob);
        source.ChangeController(game.Alice);
        Assert.Equal(!untapFirst, game.Game.IsGoadedBy(game.Alice, source));
        Assert.Equal(!untapFirst, game.Game.IsGoadedBy(game.Alice, target));
        Assert.True(game.Game.IsGoadedBy(other, target));
        game.Game.ExpireGoads(game.Alice);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(source));
        Assert.Equal([other.Id], game.Game.GoaderIdsInTurnOrder(target));
    }

    [Theory]
    [InlineData(2, "after", false)]
    [InlineData(2, "before", false)]
    [InlineData(4, "after", true)]
    [InlineData(4, "before", true)]
    [InlineData(2, "after", true)]
    [InlineData(2, "before", true)]
    [InlineData(4, "after", false)]
    [InlineData(4, "before", false)]
    public async Task TheCopiedTriggerUsesItsControllerAndTheForkUsesItsOwnSource(int seats, string gains, bool modal)
    {
        using var game = Table(seats);
        var newController = game.Players[^1];
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var replacement = (Permanent)game.Place(game.Alice, "Wall of Omens");
        var frame = TriggerProductGame.Frame(Head, Words);
        if (modal)
        {
            var modes = new EffectDef.Modal(1, 1, Seq.Of(
                new ModeDef("Goad the pair", frame.Targets, frame.Effect),
                new ModeDef("Gain 1 life", default, new EffectDef.GainLife(QuantityDef.Of(1)))));
            frame = new TriggeredAbilityDef(frame.When, modes);
            game.Script(game.Alice).QueueMode(0);
        }
        var source = await Announce(game, game.Alice, game.Alice, target, frame);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var agent = new ScriptedAgent();
        agent.QueueTargets([replacement]);
        // CR 611.2b, 707.10: the copy's "you" has a period of control of their own, begun before or after the copy was made.
        if (gains == "before") source.ChangeController(newController);
        using (game.Game.EnterScope())
            await OntoTheStack.TryCopyTriggerAsync(stack, entry, newController, game.Services.EventBus,
                game.Context(newController), Majik.Core.Decisions.AgentDecisions.Of(agent));
        if (gains == "after") source.ChangeController(newController);
        await game.ResolveAsync();

        Assert.Equal([newController.Id], game.Game.GoaderIdsInTurnOrder(source));
        Assert.Equal([newController.Id], game.Game.GoaderIdsInTurnOrder(replacement));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));

        var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(3), _ => new ScriptedAgent(),
            cardRepo: game.Services.Cards);
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        var forkTarget = (Permanent)fork.State.CardMap[replacement.InstanceId];
        Assert.Equal([newController.Id], fork.Game.GoaderIdsInTurnOrder(forkTarget));
        forkSource.ChangeController(fork.State.PlayerFor(game.Alice));
        Assert.Null(fork.Game.GoaderIdsInTurnOrder(forkSource));
        Assert.Null(fork.Game.GoaderIdsInTurnOrder(forkTarget));
        Assert.Equal([newController.Id], game.Game.GoaderIdsInTurnOrder(replacement));
    }

    [Fact]
    public async Task ASameControllerCopyAndItsForkKeepAnEndedControlPeriod()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = await Announce(game, game.Alice, game.Alice, target);
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        source.ChangeController(game.Bob);
        source.ChangeController(game.Alice);
        Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, game.Alice, game.Services.EventBus));

        var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(3), _ => new ScriptedAgent { PlainAnswers = true },
            stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        Assert.Null(game.Game.GoaderIdsInTurnOrder(source));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        Assert.Null(fork.Game.GoaderIdsInTurnOrder((Permanent)fork.State.CardMap[source.InstanceId]));
        Assert.Null(fork.Game.GoaderIdsInTurnOrder((Permanent)fork.State.CardMap[target.InstanceId]));
    }

    // CR 701.15c-d, 508.1d: one designation for each player, however many durations keep it, and each player's own two requirements.
    [Theory]
    [InlineData("static", "pair")]
    [InlineData("pair", "static")]
    [InlineData("ordinary", "pair")]
    public async Task OnePlayersDurationsAddNoRequirementAndTheLastOneEndsTheGoad(string first, string second)
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        target.ClearSummoningSickness();
        Assert.True(game.Game.Goad(game.Carol, target));
        Permanent? source = null, group = null;
        foreach (var goad in new[] { first, second }) await Begin(goad);
        CheckGoaded(game.Alice, game.Carol);

        End(first);
        CheckGoaded(game.Alice, game.Carol);
        End(second);
        CheckGoaded(game.Carol);

        async Task Begin(string goad)
        {
            switch (goad)
            {
                case "pair":
                    source = await Announce(game, game.Alice, game.Alice, target);
                    await game.ResolveAsync();
                    break;
                case "static":
                    group = StaticGoadInAGameTests.Source(game, "Creatures are goaded.");
                    break;
                default:
                    Assert.True(game.Game.Goad(game.Alice, target));
                    break;
            }
        }

        void End(string goad)
        {
            if (goad == "ordinary") game.Game.ExpireGoads(game.Alice);
            else game.Leave(goad == "pair" ? source! : group!, ZoneType.Exile);
        }

        void CheckGoaded(params Player[] goaders)
        {
            Assert.Equal(goaders.Select(player => player.Id).Order(), game.Game.GoaderIdsInTurnOrder(target)!.Order());
            var request = new AttackRequest(game.Bob, [target], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
            foreach (var defender in game.Players.Where(player => player != game.Bob))
                Assert.Equal(2 * goaders.Length - (goaders.Contains(defender) ? 1 : 0), request.RequirementsObeyed(target, defender));
        }
    }

    [Fact]
    public async Task GoadingAgainWhileTheConditionLastsHasNoEffect()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = await Announce(game, game.Alice, game.Alice, target);
        await game.ResolveAsync();

        // CR 701.15d: the player has goaded it already, so "goad" gives it no second duration.
        Assert.False(game.Game.Goad(game.Alice, target));
        game.Leave(source, ZoneType.Exile);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
    }

    [Fact]
    public async Task ASourceThatIsNoCreatureIsGoadedAndMustAttackOnceItIsOneAgain()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = await Announce(game, game.Alice, game.Alice, target);
        source.ClearSummoningSickness();
        var stripped = TypeEffects.NotACreature(source);
        game.Services.Effects.Register(stripped);
        Assert.False(source.IsEffectivelyCreature());
        await game.ResolveAsync();
        game.Services.Effects.Unregister(stripped);

        // CR 701.15b: goaded is a designation of a permanent.
        Assert.True(game.Game.IsGoadedBy(game.Alice, source));
        Assert.True(game.Game.IsGoadedBy(game.Alice, target));
        var request = new AttackRequest(game.Alice, [source], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        Assert.NotNull(request.Check(new CombatPlan([])));
    }

    [Fact]
    public async Task ACopyOfTheSourceIsNotGoadedAndItsOwnEntryStartsItsOwnPair()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var source = await Announce(game, game.Alice, game.Alice, target);
        await game.ResolveAsync();
        game.Script(game.Bob).QueueTargets([other]);
        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones).Single();
        Assert.Null(game.Game.GoaderIdsInTurnOrder(copy)); // CR 701.15b: not a copiable value.
        await game.ResolveAsync();

        Assert.Equal([game.Bob.Id], game.Game.GoaderIdsInTurnOrder(copy));
        Assert.Equal([game.Bob.Id], game.Game.GoaderIdsInTurnOrder(other));
        game.Leave(source, ZoneType.Exile);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        Assert.Equal([game.Bob.Id], game.Game.GoaderIdsInTurnOrder(other));
    }

    [Fact]
    public async Task ASecondConditionalSourceKeepsTheSameSeatBitAfterTheFirstLeaves()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var first = await Announce(game, game.Alice, game.Alice, target);
        await game.ResolveAsync();
        var second = await Announce(game, game.Alice, game.Alice, target);
        await game.ResolveAsync();

        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(target));
        Assert.Equal(2, game.Services.AttackRestrictions.RequirementCount);
        game.Leave(first, ZoneType.Exile);
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(target));
        game.Leave(second, ZoneType.Exile);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        Assert.Equal(0, game.Services.AttackRestrictions.RequirementCount);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsChooseTheForcedAttackThatHurtsThemLeast(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var attacker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Omens");
        attacker.ClearSummoningSickness();
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.Script(game.Alice).OtherTargets = request =>
        {
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            var picks = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            return picks;
        };

        var source = (Permanent)await game.EnterAsync(game.Alice, Fixture(game.Alice));
        await game.ResolveAsync();

        Assert.True(game.Game.IsGoadedBy(game.Alice, source));
        Assert.True(game.Game.IsGoadedBy(game.Alice, seats == 4 ? attacker : wall));
        Assert.False(game.Game.IsGoadedBy(game.Alice, seats == 4 ? wall : attacker));
        source.ClearSummoningSickness();
        var request = new AttackRequest(game.Alice, [source], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        Assert.Equal(2, request.RequirementsObeyed(source, game.Bob));
        Assert.NotNull(request.Check(new CombatPlan([])));
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), [source]);
        Assert.Null(request.Check(plan));
    }

    [Theory]
    [InlineData("goader")]
    [InlineData("owner")]
    [InlineData("target controller")]
    public async Task ADepartureEndsOnlyTheDesignationsThatLostTheirObjectOrDuration(string leaving)
    {
        using var game = Table(4);
        var owner = game.Carol;
        var controller = game.Alice;
        var targetOwner = game.Players[^1];
        var target = (Permanent)game.Place(targetOwner, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
        var source = await Announce(game, owner, controller, target);
        await game.ResolveAsync();
        Assert.True(game.Game.IsGoadedBy(controller, source));
        Assert.True(game.Game.IsGoadedBy(controller, target));

        var player = leaving == "goader" ? controller : leaving == "owner" ? owner : game.Bob;
        var departure = game.Game.ConcedeWhenNextChecked(player);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.Same(leaving == "target controller" ? targetOwner : game.Bob, target.Controller);
        Assert.Equal(leaving == "target controller", game.Game.IsGoadedBy(controller, target));
        Assert.Equal(leaving == "target controller", game.Game.IsGoadedBy(controller, source));
    }

    private static Card Fixture(Player owner, TriggeredAbilityDef? ability = null) => (Card)DefinitionBuild.Build(
        CardDefinition.Creature("Fixture Captain", "{G}", 3, 5)
            .WithAbility(ability ?? TriggerProductGame.Frame(Head, Words)).Build(), owner);

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static async Task<Permanent> Announce(TestGame game, Player owner, Player controller, ICard target,
        TriggeredAbilityDef? ability = null)
    {
        var source = (Permanent)Fixture(owner, ability);
        game.Place(owner, source, ZoneType.Hand);
        game.SetTurn(controller);
        game.Script(controller).QueueTargets([target]);
        using (game.Game.EnterScope())
        {
            game.MoveOntoBattlefield(controller, source);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(controller,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }

        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        return source;
    }
}
