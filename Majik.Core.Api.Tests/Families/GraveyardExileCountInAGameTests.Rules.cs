using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardExileCountInAGameTests
{
    // CR 608.2b, 715.4: an illegal target stops the chapter's instructions, not the Saga.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AChapterWithAnIllegalTargetDoesNothingAndTheSagaGoesOn(int seats)
    {
        using var game = Table(seats);
        ChapterSagaGame.Libraries(game);
        var first = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, $"I, III — {Words}\nII — Create a 1/1 white Soldier creature token.");
        await CounterAbilityGame.PutPending(game, game.Alice);
        var leyline = await game.EnterAsync(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(1, ChapterSagaGame.Lore(saga));
        Assert.Equal(ZoneType.Battlefield, saga.Zone);

        await game.RunTurnAsync(game.Alice, turn: 2);
        Assert.Equal(1, ChapterSagaGame.Army(game.Alice).Soldiers);

        using (game.Game.EnterScope()) game.Leave(leyline, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 3);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        ChapterSagaGame.Change(game, saga, 1);
        await CounterAbilityGame.PutPending(game, game.Alice);
        Assert.False(game.CheckStateBasedActions());
        Assert.Equal(ZoneType.Battlefield, saga.Zone);
        await game.EnterAsync(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, saga.Zone);
        Assert.All(game.Players, player => Assert.Equal(life[player], player.LifeTotal));
    }

    // CR 113.6c, 712.6a: a card counts by what it is in the graveyard, once.
    [Fact]
    public async Task ACardCountsByItsTypesInTheGraveyard()
    {
        using var game = Table(2);
        var fable = (Permanent)game.Place(game.Bob, "Fable of the Mirror-Breaker // Reflection of Kiki-Jiki");
        fable.MdfcState!.Transform();
        Assert.True(CurrentCharacteristics.IsCreature(fable));
        using (game.Game.EnterScope()) game.Leave(fable, ZoneType.Graveyard);
        var vehicle = game.Place(game.Bob, "Smuggler's Copter", ZoneType.Graveyard);
        var grist = game.Place(game.Bob, "Grist, the Hunger Tide", ZoneType.Graveyard);
        var dryad = game.Place(game.Bob, "Dryad Arbor", ZoneType.Graveyard);
        var life = game.Bob.LifeTotal;
        await StartChapter(game, game.Bob);
        await game.ResolveAsync();

        Assert.All([fable, vehicle, grist, dryad], card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.Equal(life - 2, game.Bob.LifeTotal);
    }

    // CR 102.3: a teammate is no opponent, whoever's graveyard it is.
    [Fact]
    public async Task ATeammateLosesNoLife()
    {
        using var game = PerOpponentTeams();
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var life = game.Players.Select(player => player.LifeTotal).ToArray();
        await StartChapter(game, game.Bob);
        await game.ResolveAsync();
        Assert.Equal([life[0], life[1], life[2] - 1, life[3] - 1], game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    public async Task ACopyOfATargetedChapterIsRefusedBeforeAnythingChanges()
    {
        using var game = Table(2);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        await StartChapter(game, game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var entry = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];
        Assert.Throws<InvalidOperationException>(() =>
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus));
        Assert.Equal(entry, Assert.Single(game.Services.Stack.TargetableOnStack()));
    }

    // The bot gives up its own large graveyard for a win, and only then.
    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, true)]
    [InlineData(false, 20, false)]
    [InlineData(true, 20, false)]
    public async Task BotsTakeTheYardThatWins(bool clientBot, int opposingLife, bool takesOwn)
    {
        using var game = new TestGame(bob: new TestSeat(Life: opposingLife));
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        for (var i = 0; i < 9; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        await ChapterSagaGame.Enter(game, game.Alice, Chapter);
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();
        Assert.Equal(takesOwn ? 12 : 0, game.Alice.Zones.Exile.Count);
        Assert.Equal(takesOwn, game.Bob.HasLost);
    }

    // CR 608.2h: a judge asking before the resolution sees the loss the target's graveyard would make.
    [Fact]
    public void TheLifeForecastReadsTheTargetsGraveyard()
    {
        using var game = Table(4);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var source = game.Place(game.Alice, "Forest");
        var effect = new EffectDef.ExileFromGraveyards(new GraveyardCards.TargetPlayers(0), new EffectDef.LoseLife(LifeLosers.EachOpponent,
            new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.Creature)));
        var probe = new LibraryTakeProbe(game.Alice, source, 0, game.Context(), [game.Bob]);
        Assert.Equal([0, -2, -2, -2], game.Players.Select(player => effect.LifeChange(probe, player)));
        Assert.Equal(0, effect.LifeChange(probe with { Targeted = [game.Carol] }, game.Bob));
    }

    private static TestGame PerOpponentTeams() => new(new TestSeat(), new TestSeat(), new TestSeat(), dave: new TestSeat(),
        seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1));
}
