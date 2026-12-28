using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PairedDrawInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingTheSoleTargetStopsBothDraws(bool concede)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 3);
        var (riker, ability) = await CastRiker(game);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));

        if (concede) game.Game.Leave(target, LeaveReason.Conceded);
        else game.Place(target, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.Empty(drawn);
        Assert.True(riker.IsTapped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task WorkFollowsTheDrawCountAndOnlyVisitsTheChosenPlayers(int count)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        Stock(game, game.Alice, count);
        Stock(game, target, count);
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()),
            Seq.Of(TargetSpec.Opponent()), new EffectDef.PlayersDraw(
                new Drawers.YouAnd(new Drawers.Target(0)), QuantityDef.Of(count)), TimingDef.AnyTime);
        var source = game.Place(game.Alice,
            DefinitionBuild.Build(CardDefinition.Artifact("Draw Work Fixture", "{1}").WithAbility(frame).Build(), game.Alice));
        var counts = 0;
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (_, _) => { counts++; return false; }, (intent, _) => intent));
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (_, _) => { attempts++; return false; }, (intent, _) => intent));
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), target));
        await game.ResolveAsync();

        Assert.Equal(count == 0 ? 0 : 2, counts);
        Assert.Equal(2 * count, attempts);
        Assert.Equal(Enumerable.Repeat(game.Alice, count).Concat(Enumerable.Repeat(target, count)),
            drawn.Select(draw => draw.Player));
    }

    [Fact]
    public async Task PhasingBlocksNewActivationsButLeavesAnAnnouncedDrawOnTheStack()
    {
        using var game = new TestGame();
        Stock(game, game.Alice, 3);
        Stock(game, game.Bob, 3);
        var (riker, ability) = await CastRiker(game);
        game.AddMana(game.Alice, "U");
        var source = riker.Ref;
        riker.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, [])));

        riker.SetPhasedStatus(null);
        Assert.True(await game.ActivateAsync(game.Alice, ability, game.Bob));
        riker.SetPhasedStatus(new(game.Alice.Id));
        var drawn = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        Assert.Equal(source, riker.Ref);
        Assert.Equal([game.Alice, game.Alice, game.Bob, game.Bob], drawn.Select(draw => draw.Player));
    }

    [Fact]
    public async Task TheCopyCanRetargetAndTheOriginalKeepsItsControllerAfterABlink()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 4);
        var (riker, ability) = await CastRiker(game);
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, ability, game.Bob));

        using var scope = game.Game.EnterScope();
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        game.Services.Effects.Register(ControlEffects.Gain(riker, game.Carol));
        Assert.Same(game.Carol, riker.Controller);
        game.Script(game.Carol).QueueYesNo(true);
        game.Script(game.Carol).QueueTargets([target]);
        var copy = await OntoTheStack.CopyActivationAsync(game.Services.Stack, original, game.Carol,
            game.Services.EventBus, game.Context(game.Carol), game.Services.Decisions);
        Assert.Same(game.Carol, copy.Controller);
        Assert.Same(target, Assert.Single(Assert.Single(copy.ChosenTargets)));
        var before = riker.Ref;
        game.Leave(riker, ZoneType.Exile);
        game.Services.Zones.MoveCardTo(riker, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(before, riker.Ref);
        await game.ResolveAsync();

        Assert.Equal([game.Carol, game.Carol, target, target, game.Alice, game.Alice, game.Bob, game.Bob],
            drawn.Select(draw => draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothShortLibrariesDrawTheirLastCardBeforeEitherPlayerLoses(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        Stock(game, game.Alice, 1);
        Stock(game, target, 1);
        var (riker, ability) = await CastRiker(game);
        game.AddMana(game.Alice, "U");
        var drawn = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
        {
            Assert.False(game.Alice.HasLost);
            Assert.False(target.HasLost);
        });

        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        await game.ResolveAsync();

        Assert.True(game.Alice.HasLost);
        Assert.True(target.HasLost);
        Assert.Equal([game.Alice, target], drawn.Select(draw => draw.Player));
        if (seats == 2) Assert.Null((await game.PlayOnAsync(game.Alice, 1, 1)).Winner);
    }

    [Fact]
    public async Task TheOpponentCanReplaceOneDrawBeforeTheirSecondDrawAndTheControllersBatch()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = game.Players[^1];
        Stock(game, game.Alice, 3);
        Stock(game, target, 7);
        var imp = game.Place(target, "Stinkweed Imp", ZoneType.Graveyard);
        var (_, ability) = await CastRiker(game);
        game.AddMana(game.Alice, "U");
        game.SetTurn(game.Bob);
        game.Script(target).QueueYesNo(true);
        var work = new List<string>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (_, _) => true,
            (intent, _) =>
            {
                work.Add($"{intent.Player.Name} requests {intent.Count}");
                return intent;
            }));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => work.Add($"{draw.Player.Name} draws after {imp.Zone}"));

        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        await game.ResolveAsync();

        Assert.Equal(["Dave requests 2", "Dave draws after Hand", "Alice requests 2", "Alice draws after Hand", "Alice draws after Hand"], work);
        Assert.Equal(1, target.Zones.Library.Count);
    }
}
