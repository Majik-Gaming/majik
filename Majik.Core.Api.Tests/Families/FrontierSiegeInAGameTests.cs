using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class FrontierSiegeInAGameTests
{
    internal const string Frontier = "Frontier Siege";

    [Fact]
    [Validates(Frontier, 1)]
    public async Task KhansAddsTwoGreenAtTheStartOfEachControllerMain()
    {
        using var game = new TestGame(carol: new());
        var siege = await CastSiege(game, game.Alice, EntryAnchor.Khans);
        foreach (var step in new[] { StepStateType.PreCombatMain, StepStateType.PostCombatMain })
        {
            game.SetTurn(game.Bob, StepStateType.Upkeep);
            await game.BeginStepAsync(step);
            Assert.Equal(0, game.Bob.ManaPool.Total);
            Assert.Equal(0, game.Alice.ManaPool.Total);

            game.SetTurn(game.Alice, StepStateType.Upkeep);
            await game.BeginStepAsync(step);
            Assert.Equal(2, game.Alice.ManaPool.Counts.Green);
            Assert.Equal(2, game.Alice.ManaPool.Total);
            game.Alice.EmptyManaPool();
        }
        Assert.Equal(EntryAnchor.Khans, siege.ChoicesMade?.AnchorWord?.Word);
    }

    [Fact]
    [Validates(Frontier, 1)]
    public async Task DragonsAnnouncesItsTargetBeforeTheControllerChoosesWhetherToFight()
    {
        using var game = new TestGame(carol: new());
        await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        var target = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Serra Angel");
        var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(entrant.Ref, waiting.TriggeringObject!.Object);
        game.Script(game.Alice).QueueTargets([target]);
        await StackPending(game);

        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(game.Alice, firing.Controller);
        Assert.Same(target, Assert.Single(Assert.Single(firing.ChosenTargets)));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Battlefield, entrant.Zone);
        Assert.Equal(2, entrant.MarkedDamage);
    }

    [Theory]
    [InlineData(2, EntryAnchor.Khans)]
    [InlineData(4, EntryAnchor.Dragons)]
    [Validates(Frontier, 0)]
    public async Task StrictCommanderSeatsBuildAndPlayTheChosenBranch(int seats, EntryAnchor word)
    {
        Assert.Empty(CardPlayability.RefusedIn([Frontier], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Commanders: ["Lathliss, Dragon Queen"]);
        var extra = seats == 4 ? deck : null;
        using var game = new TestGame(deck, deck, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var siege = await CastSiege(game, you, word);
        var installed = siege.Abilities.OfType<TriggeredAbility>()
            .Select(ability => (Ability: ability, Frame: Assert.IsAssignableFrom<TriggerProgram.FrameProgram>(ability.Program).Frame))
            .ToArray();
        Assert.Equal(2, installed.Length);
        var khans = Assert.Single(installed, branch => branch.Frame.RequiredAnchor == EntryAnchor.Khans);
        var dragons = Assert.Single(installed, branch => branch.Frame.RequiredAnchor == EntryAnchor.Dragons);
        Assert.Empty(khans.Ability.TargetRequests);
        Assert.Null(khans.Ability.OptionalPrompt);
        Assert.Single(dragons.Ability.TargetRequests);
        Assert.NotNull(dragons.Ability.OptionalPrompt);
        if (word == EntryAnchor.Khans)
        {
            await game.BeginStepAsync(StepStateType.PostCombatMain);
            Assert.Equal(2, you.ManaPool.Counts.Green);
        }
        else
        {
            var victim = game.Place(game.Alice, "Grizzly Bears");
            await game.EnterAsync(you, "Serra Angel");
            game.Script(you).QueueTargets([victim]);
            game.Script(you).QueueYesNo(true);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, victim.Zone);
        }
    }

    [Fact]
    public async Task EffectiveFlyingQualifiesAtEntryEvenIfTheGrantIsLaterRemoved()
    {
        using var game = new TestGame();
        var siege = await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        var grant = AbilityEffects.PermanentsHave(siege, ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            GrantedAbility.Keyword("Flying"));
        game.Services.Effects.Register(grant);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        Assert.True(entrant.HasEffectiveKeyword("Flying"));
        game.Services.Effects.Unregister(grant);
        Assert.False(entrant.HasEffectiveKeyword("Flying"));
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Graveyard, entrant.Zone);
    }

    [Fact]
    public async Task KhansFollowsControlAndProducesManaInAnAdditionalMain()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var siege = await CastSiege(game, game.Alice, EntryAnchor.Khans);
        siege.ChangeController(game.Bob);
        game.SetTurn(game.Alice, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        Assert.Equal(0, game.Alice.ManaPool.Total);

        var phases = new List<(StepStateType Step, int Mana)>();
        var main = false;
        game.Services.EventBus.Subscribe<StepStartedEvent>(started =>
        {
            main = started.Player == game.Bob && started.StepType is StepStateType.PreCombatMain or StepStateType.PostCombatMain;
            if (main) phases.Add((started.StepType, 0));
        });
        game.Services.EventBus.Subscribe<PriorityReceivedEvent>(priority =>
        {
            if (main && priority.Player == game.Bob)
                phases[^1] = (phases[^1].Step, Math.Max(phases[^1].Mana, game.Bob.ManaPool.Counts.Green));
        });
        game.Script(game.Bob).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional(followedByMainPhase: true);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob);
        Assert.Equal([(StepStateType.PreCombatMain, 2), (StepStateType.PostCombatMain, 2),
            (StepStateType.PostCombatMain, 2)], phases);
        Assert.Equal(0, game.Bob.ManaPool.Total);
    }

    [Fact]
    public async Task SimultaneousFlyingEntrantsKeepSeparateTargetsAndMayAnswers()
    {
        using var game = new TestGame(carol: new());
        var source = await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        await game.BeginStepAsync(StepStateType.PostCombatMain);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.EnterAsync(game.Bob, "Serra Angel");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        var first = (Permanent)game.Place(game.Alice, "Serra Angel", ZoneType.Hand);
        var second = (Permanent)game.Place(game.Alice, "Air Elemental", ZoneType.Hand);
        var bob = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carol = (Permanent)game.Place(game.Carol, "Runeclaw Bear");
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync([new(first, ZoneType.Battlefield), new(second, ZoneType.Battlefield)],
                ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null));

        var pending = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, pending.Length);
        Assert.All(pending, firing => Assert.Equal(source.Ref, firing.SourceObject));
        Assert.Contains(pending, firing => firing.TriggeringObject!.Object == first.Ref);
        Assert.Contains(pending, firing => firing.TriggeringObject!.Object == second.Ref);
        game.Script(game.Alice).QueueTriggerOrder(pending);
        game.Script(game.Alice).QueueTargets([bob]);
        game.Script(game.Alice).QueueTargets([carol]);
        await StackPending(game);

        var declined = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var accepted = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), firing => !ReferenceEquals(firing, declined));
        var saved = Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(declined.ChosenTargets)));
        var defeated = Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(accepted.ChosenTargets)));
        Assert.NotSame(saved, defeated);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, saved.Zone);
        Assert.Equal(ZoneType.Graveyard, defeated.Zone);
        Assert.Equal(0, Assert.IsAssignableFrom<Permanent>(declined.TriggeringObject!.Card).MarkedDamage);
        Assert.Equal(2, Assert.IsAssignableFrom<Permanent>(accepted.TriggeringObject!.Card).MarkedDamage);
    }

    [Fact]
    public async Task ACopyChoosesIndependentlyAndAQueuedFightKeepsItsControllerAfterTheSiegeLeaves()
    {
        using var game = new TestGame(carol: new());
        var original = await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        game.Script(game.Bob).QueueFromPile(original);
        QueueAnchor(game, game.Bob, EntryAnchor.Khans);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clever Impersonator");
        Assert.Equal(EntryAnchor.Khans, copy.ChoicesMade?.AnchorWord?.Word);

        original.ChangeController(game.Carol);
        await game.EnterAsync(game.Alice, "Serra Angel");
        await game.EnterAsync(game.Bob, "Serra Angel");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        var target = game.Place(game.Alice, "Grizzly Bears");
        var entrant = (Permanent)await game.EnterAsync(game.Carol, "Serra Angel");
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(game.Carol, firing.Controller);
        Assert.Equal(entrant.Ref, firing.TriggeringObject!.Object);
        game.Leave(original, ZoneType.Graveyard);
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(entrant));
        game.Script(game.Carol).QueueTargets([target]);
        game.Script(game.Carol).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);

        game.SetTurn(game.Bob, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        Assert.Equal(2, game.Bob.ManaPool.Counts.Green);
    }

    [Fact]
    public async Task WithNoLegalTargetThereIsNoStackEntryOrMayPrompt()
    {
        using var game = new TestGame();
        await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Mind Stone");
        var flyer = (Permanent)await game.EnterAsync(game.Alice, "Serra Angel");
        Assert.Single(game.Services.Triggers.WaitingOrDelayed);
        await StackPending(game);
        Assert.True(game.Services.Stack.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(0, flyer.MarkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReturnedFighterHasNoPartInTheOriginalFight(bool returnEntrant)
    {
        using var game = new TestGame();
        var siege = await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var flyer = (Permanent)await game.EnterAsync(game.Alice, "Serra Angel");
        game.Script(game.Alice).QueueTargets([target]);
        await StackPending(game);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Leave(siege, ZoneType.Graveyard);
        var leaves = returnEntrant ? flyer : target;
        var refBefore = leaves.Ref;
        game.Leave(leaves, ZoneType.Exile);
        game.Services.Zones.MoveCard(leaves, ZoneType.Exile, ZoneType.Battlefield, returnEntrant ? game.Alice : game.Bob);
        Assert.NotEqual(refBefore, leaves.Ref);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(0, flyer.MarkedDamage);
        Assert.Equal(0, target.MarkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFightUsesItsOwnForksFighters(bool stacked)
    {
        using var game = new TestGame();
        var siege = await CastSiege(game, game.Alice, EntryAnchor.Dragons);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var entrant = await game.EnterAsync(game.Alice, "Serra Angel");
        if (stacked)
        {
            game.Script(game.Alice).QueueTargets([target]);
            await StackPending(game);
        }
        game.Leave(siege, ZoneType.Graveyard);
        ScriptedAgent? chooser = null;
        var fork = SandboxGame.From(game.Players, new GameRandom(54), player =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (player.Id == game.Alice.Id)
            {
                chooser = agent;
                agent.QueueYesNo(true);
            }
            return agent;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        if (!stacked)
            chooser!.QueueTargets([Assert.Single(fork.Game.Players[1].Zones.Battlefield.CardsView)]);
        var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
            : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
        Assert.Equal(entrant.Ref, firing.TriggeringObject!.Object);
        Assert.NotSame(entrant, firing.TriggeringObject.Card);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Contains(fork.Game.Players[1].Zones.Graveyard.CardsView, card => card.InstanceId == target.InstanceId);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    private static async Task<Permanent> CastSiege(TestGame game, Player player, EntryAnchor word)
    {
        var siege = (Permanent)game.Place(player, Frontier, ZoneType.Hand);
        game.SetTurn(player);
        QueueAnchor(game, player, word);
        game.AddMana(player, "3G");
        Assert.True(await game.CastAsync(player, siege));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, siege.Zone);
        Assert.Equal(word, siege.ChoicesMade?.AnchorWord?.Word);
        return siege;
    }

    private static void QueueAnchor(TestGame game, Player player, EntryAnchor word) =>
        game.Script(player).QueueChoice(options => [options.Single(option => option.ToString() == word.ToString())]);

    private static async Task StackPending(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }
}
