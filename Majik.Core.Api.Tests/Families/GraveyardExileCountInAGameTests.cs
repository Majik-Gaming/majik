using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardExileCountInAGameTests
{
    private const string Words = "Exile target player's graveyard. Each opponent loses life equal to the number of creature cards exiled this way.";
    private const string Chapter = "I — " + Words;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWholeGraveyardMovesAndEveryOpponentLosesLifeForTheCreatures(int seats)
    {
        using var game = Table(seats);
        var yard = new[]
        {
            game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard),
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard),
            game.Place(game.Alice, "Forest", ZoneType.Graveyard),
        };
        var moves = game.Record<CardMovedEvent>();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
            (loss, _) => loss.Target != game.Bob && game.Bob.LifeTotal < life[game.Bob], (_, _) => null));
        var allTotalsAtFirstEvent = Array.Empty<int>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ =>
        {
            if (allTotalsAtFirstEvent.Length == 0)
                allTotalsAtFirstEvent = [.. game.Players.Select(player => player.LifeTotal)];
        });

        await StartChapter(game, game.Alice);
        await game.ResolveAsync();

        Assert.All(yard, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.NotNull(Assert.Single(moves.Where(move => move.ToZone == ZoneType.Exile)
            .Select(move => move.Simultaneous).Distinct()));
        var expected = game.Players.Select(player => life[player] - (player == game.Alice ? 0 : 2));
        Assert.Equal(expected, allTotalsAtFirstEvent);
        Assert.Equal(expected, game.Players.Select(player => player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTargetYardIsReadOnResolutionAndOnlyCommittedExilesCount(int seats)
    {
        using var game = Table(seats);
        var preexisting = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        var removed = game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        var redirected = game.Place(game.Bob, "Savannah Lions", ZoneType.Graveyard);
        var kept = game.Place(game.Bob, "Llanowar Elves", ZoneType.Graveyard);
        var added = game.Place(game.Bob, "Grizzly Bears");
        var loss = game.Record<LifeChangedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == kept && move.ToZone == ZoneType.Exile, (_, _) => null));

        var saga = await StartChapter(game, game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        if (seats == 4)
            using (game.Game.EnterScope()) saga.ChangeController(game.Carol);
        await ScenarioKit.Cast(game, game.Bob, "Noxious Revival", "G", removed);
        await ScenarioKit.Cast(game, game.Alice, "Doom Blade", "1B", added);
        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", saga);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, preexisting.Zone);
        Assert.Equal(ZoneType.Exile, added.Zone);
        Assert.Equal(ZoneType.Library, removed.Zone);
        Assert.Equal(ZoneType.Hand, redirected.Zone);
        Assert.Equal(ZoneType.Graveyard, kept.Zone);
        Assert.Equal(ZoneType.Graveyard, saga.Zone);
        Assert.Equal(seats - 1, loss.Count);
        Assert.All(loss, change =>
        {
            Assert.NotSame(game.Alice, change.Player);
            Assert.Equal(2, change.PreviousLife - change.NewLife);
        });
    }

    [Fact]
    public async Task AnExiledCardThatImmediatelyMovesAgainStillCounts()
    {
        using var game = Table(2);
        var card = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == card && move.ToZone == ZoneType.Exile)
                game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Hand, game.Bob);
        });
        var life = game.Bob.LifeTotal;
        await StartChapter(game, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, card.Zone);
        Assert.Equal(life - 1, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(ExiledGraveyardFilter.Any, 100)]
    [InlineData(ExiledGraveyardFilter.ArtifactOrLand, 40)]
    public async Task TheCountHandlesOneHundredCardsAndCountsEachMatchOnce(ExiledGraveyardFilter filter, int expected)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 200), carol: new TestSeat(Life: 200), dave: new TestSeat(Life: 200));
        var artifactLand = CardDefinition.Land("Fixture artifact land").WithType(CardType.Artifact).Build();
        for (var i = 0; i < 40; i++)
            game.Place(game.Bob, (Card)DefinitionBuild.Build(artifactLand, game.Bob), ZoneType.Graveyard);
        for (var i = 0; i < 60; i++) game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var chapter = new ChapterDef(Seq.Of(1), new EffectDef.ExileFromGraveyards(new GraveyardCards.TargetPlayers(0),
            new EffectDef.LoseLife(LifeLosers.EachOpponent, new QuantityDef.ExiledGraveyardCount(filter))),
            Seq.Of(TargetSpec.Player()));
        var saga = CardDefinition.Enchantment("Fixture Saga", "{1}").WithSubtypes(CardSubtype.Saga).WithAbility(chapter).Build();
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.EnterAsync(game.Alice, DefinitionBuild.Build(saga, game.Alice));
        await game.ResolveAsync();

        Assert.Empty(game.Bob.Zones.Graveyard.CardsView);
        Assert.Equal(100, game.Bob.Zones.Exile.Count);
        Assert.All(game.Players.Where(player => player != game.Alice), player => Assert.Equal(200 - expected, player.LifeTotal));
    }

    [Fact]
    public async Task EmptyYardResolvesAndDepartedTargetDoesNot()
    {
        using var game = Table(4);
        var resolved = game.Record<StackObjectResolvedEvent>();
        var loss = game.Record<LifeChangedEvent>();
        await StartChapter(game, game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var emptyYardChapter = game.Services.Stack.Top;
        await game.ResolveAsync();

        Assert.Contains(resolved, entry => ReferenceEquals(entry.StackObject, emptyYardChapter));
        Assert.Empty(loss);

        var otherYard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var departedYard = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        await StartChapter(game, game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var departedYardChapter = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var departs = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await departs;

        Assert.True(game.Bob.HasLost);
        Assert.True(departedYardChapter.EveryChosenTargetIsIllegal(game.Context()));
        Assert.DoesNotContain(moves, move => move.Card == departedYard && move.ToZone == ZoneType.Exile);
        Assert.Equal(ZoneType.Graveyard, otherYard.Zone);
        Assert.Empty(loss);
    }

    [Fact]
    public async Task ADepartureRequestedDuringReplacementLeavesAtTheNextCheckpoint()
    {
        using var game = Table(4);
        var bob = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        var loss = game.Record<LifeChangedEvent>();
        var lostLifeAtDeparture = 0;
        game.Services.EventBus.Subscribe<PlayerLostEvent>(left =>
        {
            if (left.Player == game.Bob)
                lostLifeAtDeparture = loss.Sum(change => change.PreviousLife - change.NewLife);
        });
        foreach (var destination in new[] { ZoneType.Hand, ZoneType.Library })
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == bob && move.ToZone == ZoneType.Exile,
                (move, _) => move with { ToZone = destination }, tag: $"Move to {destination}"));
        await StartChapter(game, game.Bob);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var replacement = new ExileReplacementAnswer();
        game.SetAgent(game.Bob, replacement);

        var resolving = game.ResolveAsync();
        Task departure;
        try
        {
            Assert.Same(replacement.Asked.Task, await Task.WhenAny(replacement.Asked.Task, resolving).WaitAsync(HangGuard.Bound));
            departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        }
        finally
        {
            replacement.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);
        await departure.WaitAsync(HangGuard.Bound);

        Assert.True(game.Bob.HasLost);
        Assert.DoesNotContain(moves, move => move.Card == bob && move.ToZone == ZoneType.Exile);
        Assert.Contains(moves, move => move.Card == other && move.ToZone == ZoneType.Exile);
        Assert.Equal(3, lostLifeAtDeparture);
    }

    private sealed class ExileReplacementAnswer : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Fact]
    public async Task CommanderMovesToCommandAfterItsExileHasPaid()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]));
        var commander = game.CommandersOf(game.Bob).Single();
        game.Place(game.Bob, commander, ZoneType.Graveyard);
        game.Script(game.Bob).QueueYesNo(true);
        var lifeWhenCommanderMoved = 0;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == commander && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Command)
                lifeWhenCommanderMoved = game.Bob.LifeTotal;
        });
        var life = game.Bob.LifeTotal;

        await StartChapter(game, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(life - 1, lifeWhenCommanderMoved);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASagaCopyHasItsOwnChapterTargetAndController(int seats)
    {
        using var game = Table(seats);
        var alice = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        var bob = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var saga = await StartChapter(game, game.Alice);
        game.Script(game.Bob).QueueTargets([game.Bob]);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(saga, game.Bob, 1, game.Services.Zones).Single();
        Assert.Equal(1, ChapterSagaGame.Lore(copy));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, alice.Zone);
        Assert.Equal(ZoneType.Exile, bob.Zone);
        foreach (var player in game.Players)
            Assert.Equal(life[player] - (player == game.Alice ? 2 : player == game.Bob ? 1 : 3), player.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ASpellCopyCountsItsOwnExiles(int seats, bool changesTarget)
    {
        using var game = Table(seats);
        var alice = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        var bob = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var chapter = Assert.IsType<ChapterDef>(Assert.Single(ChapterSagaGame.Definition(Chapter).Faces[0].Abilities));
        var definition = CardDefinition.Sorcery("Fixture graveyard exile", "{1}")
            .WithSpell(new SpellDef(chapter.Targets, chapter.Effect!)).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, card, game.Alice));
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", game.Services.Stack.Top!);
        game.Script(game.Bob).QueueTargets([changesTarget ? game.Bob : game.Alice]);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, alice.Zone);
        Assert.Equal(changesTarget ? ZoneType.Exile : ZoneType.Graveyard, bob.Zone);
        foreach (var player in game.Players)
        {
            var originalLoss = changesTarget && player != game.Alice ? 1 : 0;
            var copiedLoss = player != game.Bob ? (changesTarget ? 2 : 1) : 0;
            Assert.Equal(life[player] - originalLoss - copiedLoss, player.LifeTotal);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BotsPickTheMostValuableVisibleYard(bool clientBot, bool ownYardWorthIt)
    {
        using var game = Table(4);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var opposing = game.Place(game.Carol, "Ornithopter", ZoneType.Graveyard);
        if (ownYardWorthIt)
            for (var i = 0; i < 4; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        await ChapterSagaGame.Enter(game, game.Alice, Chapter);
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);
        await game.ResolveAsync();

        Assert.Equal(ownYardWorthIt ? ZoneType.Exile : ZoneType.Graveyard, own.Zone);
        Assert.Equal(ownYardWorthIt ? ZoneType.Graveyard : ZoneType.Exile, opposing.Zone);
    }

    [Fact]
    public void ThePrintedChapterAndItsCitationRoundTripWithOnlyThePlayerTarget()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Sins of the Father")!;
        var family = new ChapterLineFamily();
        var text = "III — " + Words;
        var reading = Assert.IsType<LineReading>(family.Read(card, text));
        Assert.Equal(text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var frame = Assert.IsType<ChapterDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.Equal(TargetSpec.Player(), Assert.Single(frame.Targets));
        Assert.Null(family.Read(ChapterSagaGame.Row(Chapter.Replace("exiled this way", "in that graveyard")),
            Chapter.Replace("exiled this way", "in that graveyard")));
        var opponent = Chapter.Replace("target player's", "target opponent's", StringComparison.Ordinal);
        Assert.Null(family.Read(ChapterSagaGame.Row(opponent), opponent));
    }

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        return new TestGame();
    }

    private static Task<Permanent> StartChapter(TestGame game, Player target)
    {
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([target]);
        return ChapterSagaGame.Enter(game, game.Alice, Chapter);
    }
}
