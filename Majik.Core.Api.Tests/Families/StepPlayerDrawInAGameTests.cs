using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("draw counts and draw-triggered damage with an independently controlled Mine at two and four seats")]
public sealed partial class StepPlayerDrawInAGameTests
{
    private const string Mine = "Howling Mine";
    private const string MineLine =
        "At the beginning of each player's draw step, if this artifact is untapped, that player draws an additional card.";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePrintedAbilityDrawsForTheStepPlayerAfterTheTurnDraw(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var active = game.Players[^1];
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(MineLine,
            new CardEntity { Name = Mine, TypeLine = "Artifact", OracleText = MineLine }, out _);
        Assert.NotNull(frame);
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Artifact(Mine, "{2}").WithAbility(frame).Build(), game.Alice));
        for (var i = 0; i < 4; i++) game.Place(active, "Island", ZoneType.Library);
        var drawn = game.Record<CardDrawnEvent>();
        var checkedStack = false;
        game.Script(active).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            Assert.Same(active, Assert.Single(drawn).Player);
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Same(source, trigger.Source);
            Assert.Same(game.Alice, trigger.Controller);
            checkedStack = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);

        Assert.True(checkedStack);
        Assert.Equal([active, active], drawn.Select(draw => draw.Player));
    }

    public static TheoryData<string, int, int, int> Cards => new()
    {
        { "Dictate of Kruphix", 1, 0, 0 },
        { "Font of Mythos", 2, 0, 0 },
        { Mine, 1, 0, 0 },
        { "Kami of the Crescent Moon", 1, 0, 0 },
        { "Nekusar, the Mindrazer", 1, 0, 1 },
        { "Spiteful Visions", 1, 1, 1 },
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachCardDrawsForEverySeatWithAnotherDrawEffect(string name, int extra, int ownDamage, int foeDamage)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Stocked(seats);
            var controller = game.Alice;
            var second = game.Players[^1];
            game.Place(controller, name);
            game.Place(second, Mine);
            foreach (var active in game.Players)
            {
                var hand = active.Zones.Hand.Count;
                var life = active.LifeTotal;
                await game.RunTurnAsync(active);
                Assert.Equal(hand + 2 + extra, active.Zones.Hand.Count);
                Assert.Equal(life - (2 + extra) * (active == controller ? ownDamage : foeDamage), active.LifeTotal);
            }
        }
    }

    [Theory]
    [InlineData("tapped before the step", 1)]
    [InlineData("tapped in response", 1)]
    [InlineData("left untapped", 2)]
    [InlineData("left tapped and returned untapped", 1)]
    public async Task MineReadsTheStatusOfItsOwnIncarnation(string change, int draws)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Stocked(seats);
            var active = game.Players[^1];
            var source = (Permanent)game.Place(game.Alice, Mine);
            if (change == "tapped before the step")
                game.Script(active).QueuePriorityAt(StepStateType.Upkeep, _ =>
                {
                    source.Tap();
                    return PriorityAction.Pass;
                });
            game.Script(active).QueuePriorityAt(StepStateType.Draw, _ =>
            {
                Assert.Equal(change == "tapped before the step" ? 0 : 1, game.Services.Stack.GetAll().Count);
                switch (change)
                {
                    case "tapped before the step":
                        source.Untap();
                        break;
                    case "tapped in response":
                        source.Tap();
                        break;
                    case "left untapped":
                        game.Leave(source, ZoneType.Exile);
                        break;
                    case "left tapped and returned untapped":
                        source.Tap();
                        game.Leave(source, ZoneType.Exile);
                        game.MoveOntoBattlefield(game.Alice, source);
                        Assert.False(source.IsTapped);
                        break;
                }
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(active);
            Assert.Equal(draws, active.Zones.Hand.Count);
        }
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 2)]
    public async Task OnlyActualDrawStepsTrigger(int seats, int draws)
    {
        using var game = Stocked(seats);
        game.Place(game.Alice, Mine);
        await game.RunTurnAsync(game.Alice, turn: 1);
        Assert.Equal(draws, game.Alice.Zones.Hand.Count);
        using (game.Game.EnterScope()) SkipDrawRegistry.AddSkip(game, p => p == game.Bob);
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(0, game.Bob.Zones.Hand.Count);
        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(0, game.Bob.Zones.Hand.Count);
    }

    [Fact]
    public async Task ReplacingTheTurnDrawDoesNotReplaceTheAdditionalDraw()
    {
        using var game = Stocked(4);
        var drawer = game.Players[^1];
        game.Place(game.Alice, Mine);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == drawer, (intent, _) => ++attempts == 1 ? null : intent));
        await game.RunTurnAsync(drawer);
        Assert.Equal(2, attempts);
        Assert.Equal(1, drawer.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheDrawerOrdersCompetingReplacementsAndChoosesAgainForTheAdditionalDraw()
    {
        using var game = Stocked(4);
        var drawer = game.Players[^1];
        game.Place(game.Alice, Mine);
        var first = game.Place(drawer, "Stinkweed Imp", ZoneType.Graveyard);
        var second = game.Place(drawer, "Stinkweed Imp", ZoneType.Graveyard);
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(drawer).QueueReplacementOrder(1);
        game.Script(drawer).QueueYesNo(true);
        game.Script(drawer).QueueYesNo(false);
        await game.RunTurnAsync(drawer);
        Assert.Same(drawer, Assert.Single(drawn).Player);
        Assert.Contains(second, drawer.Zones.Hand.CardsView);
        Assert.Contains(first, drawer.Zones.Graveyard.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedPlayerDoesNotDrawOrKeepAnAbility(bool controllerLeaves)
    {
        using var game = Stocked(4);
        var drawer = game.Players[^1];
        game.Place(game.Alice, Mine);
        var draws = game.Record<CardDrawnEvent>();
        game.Script(drawer).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            game.Game.Leave(controllerLeaves ? game.Alice : drawer, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(drawer);
        Assert.Same(drawer, Assert.Single(draws).Player);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForcedFruitionDrawsSevenForTheOpposingCaster(int seats)
    {
        using var game = Stocked(seats);
        var caster = game.Players[^1];
        game.Place(game.Alice, "Forced Fruition");
        game.Place(game.Alice, Mine);
        await game.RunTurnAsync(caster);
        game.SetTurn(caster);
        game.AddMana(caster, "U");
        var spell = game.Place(caster, "Opt", ZoneType.Hand);
        Assert.True(await game.CastAsync(caster, spell));
        Assert.IsType<TriggeredAbility>(game.Services.Triggers.QueuedSince(0).Single());
        await game.ResolveAsync();
        Assert.Equal(10, caster.Zones.Hand.Count);
        Assert.Equal(0, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NimAbominationLosesLifeOnlyWhenUntappedAtItsOwnEndStep(int seats)
    {
        using var game = Stocked(seats);
        var source = (Permanent)game.Place(game.Alice, "Nim Abomination");
        game.Place(game.Players[^1], Mine);
        var life = game.Alice.LifeTotal;
        await game.RunTurnAsync(game.Players[^1]);
        Assert.Equal(life, game.Alice.LifeTotal);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(life - 3, game.Alice.LifeTotal);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            source.Tap();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(life - 3, game.Alice.LifeTotal);
    }

    private static TestGame Stocked(int seats)
    {
        var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        foreach (var player in game.Players)
            for (var i = 0; i < 12; i++) game.Place(player, "Island", ZoneType.Library);
        return game;
    }
}
