using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.CardData.Sagas;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SinsOfTheFatherInAGameTests
{
    private const string Name = "Sins of the Father";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void APlayersGameAdmitsTheSaga(int seats) =>
        CardPlayability.RefusedIn([Name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    // CR 109.5, 800.4a, 903.9a: II and III belong to the new controller, and only remaining opponents count.
    [Fact]
    public async Task AStolenSagaIgnoresASeatThatLeftAndCountsTheExiledCommander()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]),
            carol: new TestSeat(Commanders: ["Sram, Senior Edificer"]),
            dave: new TestSeat(Commanders: ["Squee, Dubious Monarch"]));
        ChapterSagaGame.Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await Cast(game);
        using (game.Game.EnterScope()) saga.ChangeController(game.Carol);
        await game.RunTurnAsync(game.Carol, turn: 2);
        ChapterSagaGame.Tokens(game.Carol, "Klingon").Should().HaveCount(3);
        ChapterSagaGame.Tokens(game.Alice, "Klingon").Should().BeEmpty();

        var leaving = game.Game.ConcedeWhenNextChecked(game.Game.PlayersAsSetUp[3]);
        await game.ResolveAsync();
        await leaving;
        var commander = game.CommandersOf(game.Bob).Single();
        game.Place(game.Bob, commander, ZoneType.Graveyard);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Carol).QueueTargets([game.Bob]);
        var life = game.Game.PlayersAsSetUp.ToDictionary(player => player, player => player.LifeTotal);
        var moves = game.Record<CardMovedEvent>();
        await game.RunTurnAsync(game.Carol, turn: 3);

        game.Script(game.Carol).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates
            .Should().BeEquivalentTo(new object[] { game.Alice, game.Bob, game.Carol });
        moves.Should().Contain(move => move.Card == commander
            && move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Exile);
        commander.Zone.Should().Be(ZoneType.Command);
        foreach (var player in game.Game.PlayersAsSetUp)
            player.LifeTotal.Should().Be(life[player] - (player == game.Alice || player == game.Bob ? 1 : 0));
        saga.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Graveyard.CardsView.Should().Contain(saga);
    }

    // CR 603.3b, 704.5s: crossing both thresholds at once lets the controller put III above or below II.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothChaptersResolveInTheChosenOrderBeforeTheSagaIsSacrificed(bool thirdFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await Cast(game);
        var card = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        game.Script(game.Alice).QueueTriggerOrder(pending => pending.OrderBy(ability =>
            (thirdFirst ? 1 : -1) * ((SagaChapter)ability.Condition).Number).ToArray());
        game.Script(game.Alice).QueueTargets([game.Bob]);
        ChapterSagaGame.Change(game, saga, 2);
        await CounterAbilityGame.PutPending(game, game.Alice);
        game.Services.Stack.Count.Should().Be(2);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        var exiled = moves.FindIndex(move => move.Card == card && move.ToZone == ZoneType.Exile);
        var created = moves.FindIndex(move => move.Card is Permanent { IsToken: true } && move.ToZone == ZoneType.Battlefield);
        var sacrificed = moves.FindIndex(move => move.Card == saga && move.ToZone == ZoneType.Graveyard);
        (thirdFirst ? new[] { exiled, created, sacrificed } : [created, exiled, sacrificed])
            .Should().OnlyContain(index => index >= 0).And.BeInAscendingOrder();
        sacrifices.Should().ContainSingle().Which.SacrificedCard.Should().BeSameAs(saga);
    }

    [Fact]
    public async Task DoubledProliferationCrossesBothRemainingChapters()
    {
        using var game = new TestGame();
        ChapterSagaGame.Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await Cast(game);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var yard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueChoice(options => options.Where(option => ReferenceEquals(option, saga)).ToArray());
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await ScenarioKit.Cast(game, game.Alice, "Steady Progress", "2U");
        await game.ResolveAsync();

        ChapterSagaGame.Tokens(game.Alice, "Klingon").Should().HaveCount(2);
        yard.Zone.Should().Be(ZoneType.Exile);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 113.7a, 608.2b, 704.5s: the announced chapter survives its source, and can leave without resolving.
    [Theory]
    [InlineData("Disenchant", "1W", true)]
    [InlineData("Tale's End", "1U", false)]
    [InlineData(null, null, false)]
    public async Task TheAnnouncedThirdChapterUsesItsHeldTarget(string? response, string? mana, bool resolves)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var saga = await Cast(game);
        var card = game.Place(game.Bob, "Ornithopter", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var carolLife = game.Carol.LifeTotal;
        game.Script(game.Alice).QueueTargets([game.Bob]);
        ChapterSagaGame.Change(game, saga, 2);
        await CounterAbilityGame.PutPending(game, game.Alice);
        var chapter = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Single(ability => ability.Condition is SagaChapter { Number: 3 });
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle();
        card.Zone.Should().Be(ZoneType.Graveyard);

        var departure = Task.CompletedTask;
        if (response is null)
            departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        else
            await ScenarioKit.Cast(game, game.Carol, response, mana!, resolves ? saga : chapter);
        await game.ResolveAsync();
        await departure;

        moves.Any(move => move.Card == card && move.ToZone == ZoneType.Exile).Should().Be(resolves);
        game.Carol.LifeTotal.Should().Be(carolLife - (resolves ? 1 : 0));
        saga.Zone.Should().Be(ZoneType.Graveyard);
        sacrifices.Count(death => death.SacrificedCard == saga).Should().Be(resolves ? 0 : 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsCastTheSagaAndWeighTheirOwnGraveyard(bool clientBot, bool ownYardWorthIt)
    {
        using var game = new TestGame(playersGame: true);
        game.SetTurn(game.Alice);
        var saga = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        var ownYard = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        var otherYard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        if (ownYardWorthIt)
            for (var i = 0; i < 4; i++) game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        foreach (var source in new[] { "Swamp", "Mountain", "Wastes", "Wastes", "Wastes" })
            game.Place(game.Alice, source);
        game.SetAgent(game.Alice,
            clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Battlefield, "the bot spends its mana to cast the Saga");
        ChapterSagaGame.Change(game, saga, 2);
        await game.ResolveAsync();

        ownYard.Zone.Should().Be(ownYardWorthIt ? ZoneType.Exile : ZoneType.Graveyard);
        otherYard.Zone.Should().Be(ownYardWorthIt ? ZoneType.Graveyard : ZoneType.Exile);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ChapterThreeKeepsItsAnnouncedPlayerInAForkAndThroughSaveAndReplay()
    {
        const int seed = PlacedTable.Seed;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var table = Position();
        var live = table.Facade;
        table.Saga.Abilities.OfType<ITriggeredAbility>().Select(ability => ability.Condition).Should().Contain(new SagaChapter(3));
        ChapterSagaGame.Lore(table.Saga).Should().Be(2);
        await table.StartAsync(prompt => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
            ? new ChooseTargetsCommand([live.Bob.Id]) : null);
        var chapter = live.LiveStack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle().Subject;
        chapter.Condition.Should().Be(new SagaChapter(3));
        var atSave = Fingerprint(live);

        var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.LiveStack, live.Game.Services.TurnState, live.Game.Services.Cards);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        fork.State.PlayerFor(live.Bob).Zones.Exile.CardsView.Should().ContainSingle(card => card.Name == "Ornithopter");
        fork.State.PlayerFor(live.Alice).Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == Name);
        Fingerprint(live).Should().Be(atSave);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)), default).WaitAsync(HangGuard.Bound);
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        Fingerprint(replay).Should().Be(atSave);

        await table.Pass(_ => live.LiveStack.Count == 0);
        while (replay.LiveStack.Count > 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        foreach (var game in new[] { live, replay })
        {
            game.Bob.Zones.Exile.CardsView.Should().ContainSingle(card => card.Name == "Ornithopter");
            game.Alice.Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == "Grizzly Bears");
            game.Alice.Zones.Graveyard.CardsView.Should().ContainSingle(card => card.Name == Name);
            game.Bob.LifeTotal.Should().Be(19);
        }
        Fingerprint(replay).Should().Be(Fingerprint(live));

        static PlacedTable Position() => new(2, game =>
        {
            var saga = (Permanent)game.Game.CreateCard(game.Alice, Name);
            saga.Counters.Add(CounterType.Lore, 2);
            game.Place(game.Alice, game.Game.CreateCard(game.Alice, "Grizzly Bears"), ZoneType.Graveyard);
            game.Place(game.Bob, game.Game.CreateCard(game.Bob, "Ornithopter"), ZoneType.Graveyard);
            return saga;
        });

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<Permanent> Cast(TestGame game)
    {
        var saga = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "3BR");
        (await game.CastAsync(game.Alice, saga)).Should().BeTrue();
        await game.ResolveAsync();
        return saga;
    }
}
