using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ConditionalStepInAGameTests
{
    private const string Visions = "Fevered Visions";
    private const string Printed = "At the beginning of each player's end step, that player draws a card. "
        + "If the player is your opponent and has four or more cards in hand, this enchantment deals 2 damage to that player.";

    [Theory]
    [InlineData(EachPlayerStepEventGame.End, true)]
    [InlineData("At the beginning of your end step", false)]
    [InlineData("Whenever this creature attacks", false)]
    public void TheTriggerProductRequiresAnEventPlayerForTheConditionalStep(string head, bool allowed)
    {
        const string words = "draw a card. If the player is your opponent and has four or more cards in hand, you gain 2 life";
        Assert.Equal(allowed, TriggerProductGame.Allowed(head, words));
    }

    [Theory]
    [InlineData(2, 2, false, 2)]
    [InlineData(4, 2, false, 2)]
    [InlineData(4, 1, false, 0)]
    [InlineData(4, 2, true, 0)]
    public async Task TheEndStepDrawCompletesBeforeTheHandCheck(int seats, int hand, bool ownTurn, int damage)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var active = ownTurn ? game.Alice : game.Players[^1];
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(Printed,
            new CardEntity { Name = Visions, TypeLine = "Enchantment", OracleText = Printed }, out _);
        Assert.NotNull(frame);
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment(Visions, "{1}{U}{R}").WithAbility(frame).Build(), game.Alice));
        for (var i = 0; i < hand; i++) game.Place(active, "Island", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(active, "Island", ZoneType.Library);

        var life = active.LifeTotal;
        var sawTrigger = false;
        var sawNextPriority = false;
        game.Script(active).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.Same(source, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll())).Source);
            Assert.Equal(hand + 1, active.Zones.Hand.Count);
            sawTrigger = true;
            return PriorityAction.Pass;
        });
        game.Script(active).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.Empty(game.Services.Stack.GetAll());
            Assert.Equal(hand + 2, active.Zones.Hand.Count);
            Assert.Equal(life - damage, active.LifeTotal);
            sawNextPriority = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        Assert.True(sawTrigger);
        Assert.True(sawNextPriority);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoEndStepTriggersCountTheHandSeparately(int seats)
    {
        using var game = Board(seats);
        var active = game.Players[^1];
        game.Place(game.Alice, Visions);
        game.Place(game.Alice, Visions);
        FillHand(game, active, 2);
        var before = active.LifeTotal;
        game.SetTurn(active);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(4, active.Zones.Hand.Count);
        Assert.Equal(before - 2, active.LifeTotal);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(6, active.Zones.Hand.Count);
        Assert.Equal(before - 6, active.LifeTotal);
    }

    [Theory]
    [InlineData(2, 3, true, 2)]
    [InlineData(4, 3, false, 0)]
    [InlineData(4, 4, false, 2)]
    [InlineData(4, 3, true, 2)]
    public async Task TheCheckUsesTheHandAfterTheDrawReplacement(int seats, int hand, bool dredge, int damage)
    {
        using var game = Board(seats);
        var active = game.Players[^1];
        game.Place(game.Alice, Visions);
        FillHand(game, active, hand);
        var before = active.LifeTotal;
        if (dredge)
        {
            game.Place(active, "Stinkweed Imp", ZoneType.Graveyard);
            game.Script(active).QueueYesNo(true);
        }
        else
            game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                (intent, _) => intent.Player == active, (_, _) => null));
        game.SetTurn(active);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(before - damage, active.LifeTotal);
        Assert.Equal(hand + (dredge ? 1 : 0), active.Zones.Hand.Count);
        if (dredge) Assert.Contains(active.Zones.Hand.CardsView, card => card.Name == "Stinkweed Imp");
    }

    [Theory]
    [SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCheckCountsACardTakenWithAbundance(int seats)
    {
        using var game = Board(seats);
        var active = game.Players[^1];
        game.Place(game.Alice, Visions);
        game.Place(active, "Abundance");
        FillHand(game, active, 3);
        var top = active.Zones.Library.CardsView[0];
        var life = active.LifeTotal;
        var draws = game.Record<CardDrawnEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        game.SetTurn(active);
        game.Script(active).QueueMode(1);

        await game.BeginStepAsync(StepStateType.End);

        Assert.Empty(draws);
        Assert.Same(top, Assert.Single(reveals).Card);
        Assert.Contains(top, active.Zones.Hand.CardsView);
        Assert.Equal(4, active.Zones.Hand.Count);
        Assert.Equal(life - 2, active.LifeTotal);
    }

    [Fact]
    public async Task AReplacementThatDrawsTwoCardsCanReachTheThreshold()
    {
        using var game = Board(4);
        var active = game.Players[^1];
        game.Place(game.Alice, Visions);
        var doubleDraw = new DrawReplacementDef(TriggerPlayer.You, new EffectDef.Draw(QuantityDef.Of(2)));
        var definition = CardDefinition.Enchantment("Fixture Source", "{1}").WithAbility(doubleDraw).Build();
        game.Place(active, (Card)DefinitionBuild.Build(definition, active));
        FillHand(game, active, 2);
        var before = active.LifeTotal;
        game.SetTurn(active);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(4, active.Zones.Hand.Count);
        Assert.Equal(before - 2, active.LifeTotal);
    }

    [Theory]
    [InlineData("change control", 4, 2)]
    [InlineData("exile", 4, 2)]
    [InlineData("blink", 4, 2)]
    [InlineData("copy", 5, 2)]
    [InlineData("concede", 3, 0)]
    public async Task TheStackKeepsThePlayerAndControllerOfTheFiring(string action, int cards, int damage)
    {
        using var game = Board(4);
        var active = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Visions);
        FillHand(game, active, 3);
        var before = active.LifeTotal;
        var drawn = game.Record<CardDrawnEvent>();
        game.SetTurn(active);
        game.Script(active).QueuePriorityAt(StepStateType.End, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableOnStack().OfType<StackEntry>());
            var firing = Assert.IsType<TriggeredAbility>(entry.Object);
            Assert.Same(active, firing.TriggeringPlayer);
            Assert.Same(game.Alice, firing.Controller);
            switch (action)
            {
                case "change control":
                    source.ChangeController(active);
                    break;
                case "exile":
                    game.Leave(source, ZoneType.Exile);
                    break;
                case "blink":
                    var original = source.Ref;
                    game.Leave(source, ZoneType.Exile);
                    game.MoveOntoBattlefield(active, source);
                    Assert.NotEqual(original, source.Ref);
                    break;
                case "copy":
                    Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, entry, active, game.Services.EventBus));
                    break;
                case "concede":
                    game.Game.Leave(active, LeaveReason.Conceded);
                    break;
            }
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        if (action == "concede")
        {
            Assert.True(active.HasLost);
            Assert.Empty(drawn);
        }
        else Assert.Equal(cards, active.Zones.Hand.Count);
        Assert.Equal(before - damage, active.LifeTotal);
    }

    [Fact]
    public async Task TheStepPlayerDrawsWithoutDamageWhenOnTheControllersTeam()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = Board(4, teams);
        Assert.False(game.Game.AreOpponents(game.Alice.Id, game.Bob.Id));
        game.Place(game.Alice, Visions);
        FillHand(game, game.Bob, 3);
        var before = game.Bob.LifeTotal;
        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(4, game.Bob.Zones.Hand.Count);
        Assert.Equal(before, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, false, 3, 4)]
    [InlineData(true, false, 2, 4)]
    [InlineData(false, true, 3, 3)]
    public async Task APostPlacementConditionReadsTheCountersActuallyPlaced(bool doubles, bool prevents, int start, int end)
    {
        const string line = "At the beginning of your end step, put a quest counter on this enchantment. "
            + "Then if it has four or more quest counters on it, draw a card.";
        using var game = Board(4);
        var you = game.Alice;
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line,
            new CardEntity { Name = "Fixture Source", TypeLine = "Enchantment", OracleText = line }, out _);
        Assert.NotNull(frame);
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment("Fixture Source", "{1}").WithAbility(frame).Build(), you));
        source.Counters.Add(CounterType.Quest, start);
        if (doubles) game.Place(you, "Doubling Season");
        if (prevents) game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(end, source.Counters.Count(CounterType.Quest));
        Assert.Equal(end == 4 ? 1 : 0, you.Zones.Hand.Count);
    }

    [Fact]
    public async Task DamageUsesTheSourcesLastKnownLifelinkInfectAndColor()
    {
        using var game = Board(4);
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(Printed,
            new CardEntity { Name = Visions, TypeLine = "Enchantment", OracleText = Printed }, out _);
        Assert.NotNull(frame);
        var fixture = CardDefinition.Enchantment("Fixture Source", "{1}")
            .WithKeyword("Lifelink").WithKeyword("Infect").WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture.Build(), game.Alice));
        game.Services.Effects.Register(ColorEffects.BecomesColors(source, [ManaColor.Red]));
        DamageIntent? damage = null;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) =>
            {
                damage = intent;
                return false;
            }, (intent, _) => intent));
        var active = game.Players[^1];
        FillHand(game, active, 3);
        var sourceLife = game.Alice.LifeTotal;
        var recipientLife = active.LifeTotal;
        game.SetTurn(active);
        game.Script(active).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.Leave(source, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(sourceLife + 2, game.Alice.LifeTotal);
        Assert.Equal(recipientLife, active.LifeTotal);
        Assert.Equal(2, active.PoisonCounters);
        Assert.NotNull(damage);
        Assert.Contains(ManaColor.Red, damage.SourceColors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task EachFiringDrawsAndChecksOnce(int copies)
    {
        using var game = Board(4);
        var active = game.Players[^1];
        active.LifeTotal = 1000;
        FillHand(game, active, 3);
        for (var i = 0; i < copies; i++)
        {
            game.Place(game.Alice, Visions);
            game.Place(active, "Island", ZoneType.Library);
        }
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(active);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(copies, firings.Count);
        Assert.Equal(copies, draws.Count);
        Assert.Equal(1000 - 2 * copies, active.LifeTotal);
    }

    [Fact]
    public void TheBotForecastAllocatesNothingForAnOrdinaryDrawEffect()
    {
        using var game = Board(4);
        var mine = game.Place(game.Alice, "Howling Mine");
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var result = 0;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1000; i++)
                result += ConditionalEndStepDrawPolicy.ProjectedDamage(game.Alice, mine.Abilities, game.Bob, 3);
        });
        Assert.Equal(0, bytes.RequireClean());
        Assert.Equal(0, result);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsValueTheDamageToOpponentsWithFullHands(bool desktop, int seats)
    {
        using var game = Board(seats);
        var you = game.Alice;
        var visions = game.Place(you, Visions, ZoneType.Hand);
        for (var i = 0; i < 5; i++) game.Place(you, "Hill Giant", ZoneType.Hand);
        foreach (var opponent in game.Players.Skip(1)) FillHand(game, opponent, 3);
        game.Place(you, "Island");
        game.Place(you, "Mountain");
        game.Place(you, "Wastes");
        game.SetTurn(you);
        Assert.True(EntryReturnPolicy.WorthCasting(visions, you, game.Context(you)));
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, visions.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPlayZeroCostCardsBeforeTheOpposingEndStepDraw(bool desktop)
    {
        using var game = Board(4);
        var you = game.Alice;
        game.Place(game.Bob, Visions);
        var land = game.Place(you, "Island", ZoneType.Hand);
        var free = game.Place(you, "Memnite", ZoneType.Hand);
        game.Place(you, "Hill Giant", ZoneType.Hand);
        game.Place(you, "Hill Giant", ZoneType.Hand);
        var life = you.LifeTotal;
        game.SetTurn(you);
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Battlefield, free.Zone);
        Assert.Equal(3, you.Zones.Hand.Count);
        Assert.Equal(life, you.LifeTotal);
    }

    private static TestGame Board(int seats, ImmutableDictionary<int, int>? teams = null)
    {
        var game = teams is null ? Table.New(atLeast: seats)
            : new TestGame(carol: new(), dave: new(), seatTeams: teams);
        foreach (var player in game.Players)
            for (var i = 0; i < 12; i++) game.Place(player, "Island", ZoneType.Library);
        return game;
    }

    private static void FillHand(TestGame game, Majik.Core.Players.Player player, int count)
    {
        for (var i = 0; i < count; i++) game.Place(player, "Island", ZoneType.Hand);
    }
}
