using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BoundedTargetCountersInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SecondDrawOffersUpToThreeAndPlacesOneOnEachChoice(int seats, bool none)
    {
        using var game = seats == 2
            ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        game.SetTurn(game.Bob);
        Draw(game, you);

        var frame = Assert.IsType<TriggeredAbilityDef>(TriggerProductGame.TryFrame(
            "Whenever you draw your second card each turn",
            "put a +1/+1 counter on each of up to three target creatures"));
        game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Doctor", "", 2, 4)
            .WithAbility(frame).Build(), you));
        var own = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Grizzly Bears"));
        var opposing = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Grizzly Bears"));
        game.Place(you, "Doubling Season");
        var placements = game.Record<CounterAddedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        var announced = new List<(int Own, int Opposing)>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ => announced.Add((
            own.Counters.Count(CounterType.PlusOnePlusOne), opposing.Counters.Count(CounterType.PlusOnePlusOne))));
        var choices = 0;
        game.Script(you).OtherTargets = request =>
        {
            choices++;
            Assert.Equal((0, 3), (request.MinTargets, request.MaxTargets));
            Assert.Contains(own, request.LegalCandidates);
            Assert.Contains(opposing, request.LegalCandidates);
            return none ? [] : [own, opposing];
        };
        Draw(game, you);
        await game.ResolveAsync();

        Assert.Equal(1, choices);
        Assert.Equal(none ? 0 : 2, own.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(none ? 0 : 1, opposing.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(none ? 0 : 2, placements.Count);
        Assert.All(announced, counters => Assert.Equal((2, 1), counters));
        Assert.Single(resolved.Select(item => item.StackObject).OfType<TriggeredAbility>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsPlaceCountersOnTheSideTheyHelp(bool clientBot, bool harmful)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var theirs = Enumerable.Range(0, 3).Select(_ => TriggerEventGame.Creature(game, game.Bob)).ToArray();
        var yours = Enumerable.Range(0, 3).Select(_ => TriggerEventGame.Creature(game, you)).ToArray();
        var kind = harmful ? CounterType.MinusOneMinusOne : CounterType.PlusOnePlusOne;
        var row = new CardEntity { Name = "Fixture Placement", TypeLine = "Enchantment" };
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            harmful ? "When this enchantment enters, put a -1/-1 counter on each of up to three target creatures."
                : "When this enchantment enters, put a +1/+1 counter on each of up to three target creatures.", row, out _));
        var card = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Placement", "")
            .WithAbility(frame).Build(), you);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.Script(you).OtherTargets = request =>
            bot.ChooseTargetsAsync(game.Context(you), request).GetAwaiter().GetResult();

        await game.EnterAsync(you, card);
        await game.ResolveAsync();

        Assert.All(harmful ? theirs : yours, target => Assert.Equal(1, target.Counters.Count(kind)));
        Assert.All(harmful ? yours : theirs, target => Assert.Equal(0, target.Counters.Count(kind)));
    }

    [Fact]
    public async Task SupportOnAPermanentExcludesTheSourceAndLetsTheOpponentBeChosen()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var other = TriggerEventGame.Creature(game, game.Bob);
        var frame = TriggerProductGame.Frame("When this creature enters", "support 2");
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Support", "", 2, 2)
            .WithAbility(frame).Build(), you);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, 2), (request.MinTargets, request.MaxTargets));
            Assert.DoesNotContain(source, request.LegalCandidates);
            Assert.Contains(other, request.LegalCandidates);
            return [other];
        };

        await game.EnterAsync(you, source);
        await game.ResolveAsync();

        Assert.Equal(1, other.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task BeverlyIgnoresAReplacedDrawAndTheAnnouncedTriggerOutlivesItsSource()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        game.SetTurn(game.Bob);
        var source = game.Place(you, "Beverly Crusher, Ship's Doctor");
        var returning = TriggerEventGame.Creature(game, you);
        var survivor = TriggerEventGame.Creature(game, game.Bob);
        Draw(game, you);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == you, (_, _) => null, oneShot: true));
        using (game.Game.EnterScope()) Assert.Empty(Fx.DrawCardsForTests(you, 1));
        await game.ResolveAsync();
        Assert.Empty(game.Script(you).TargetRequestsSeen);

        game.Script(you).QueueTargets([returning, survivor]);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Leave(source, ZoneType.Graveyard);
            game.Leave(returning, ZoneType.Exile);
            game.Services.Zones.MoveCard(returning, ZoneType.Exile, ZoneType.Battlefield, you);
            return PriorityAction.Pass;
        });
        Draw(game, you);
        await game.ResolveAsync();

        Assert.Equal(0, returning.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, survivor.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AChapterPutsTheFullStunAmountOnEachTappedTarget()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var own = TriggerEventGame.Creature(game, you);
        var opposing = TriggerEventGame.Creature(game, game.Bob);
        var untapped = TriggerEventGame.Creature(game, game.Bob);
        using (game.Game.EnterScope())
        {
            own.Tap();
            opposing.Tap();
        }
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, 2), (request.MinTargets, request.MaxTargets));
            Assert.DoesNotContain(untapped, request.LegalCandidates);
            return [own, opposing];
        };
        await ChapterSagaGame.Enter(game, you, "I — Put two stun counters on each of up to two target tapped creatures.");
        await game.ResolveAsync();

        Assert.Equal(2, own.Counters.Count(CounterType.Stun));
        Assert.Equal(2, opposing.Counters.Count(CounterType.Stun));
        Assert.Equal(0, untapped.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CapturedByLagacsRestrictsItsHostAndSupportsTwoCreatures(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var foe = game.Players[^1];
        var host = TriggerEventGame.Creature(game, foe);
        var own = TriggerEventGame.Creature(game, you);
        var other = TriggerEventGame.Creature(game, foe);
        host.ClearSummoningSickness();
        var aura = (Permanent)game.Place(you, "Captured by Lagacs", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1GW");
        Assert.True(await game.CastAsync(you, aura, host));
        game.Script(you).QueueTargets([own, other]);
        await game.ResolveAsync();

        Assert.Same(host, aura.AttachedTo);
        Assert.False(BlockLegality.CanAttack(host, out _));
        Assert.False(BlockLegality.CanBlock(host, own, out _));
        Assert.Equal(0, host.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, own.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, other.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static void Draw(TestGame game, Player player)
    {
        using var scope = game.Game.EnterScope();
        Assert.Single(Fx.DrawCardsForTests(player, 1));
    }
}
