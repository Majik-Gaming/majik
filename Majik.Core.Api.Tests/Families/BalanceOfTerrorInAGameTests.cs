using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Sagas;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BalanceOfTerrorInAGameTests
{
    private const string Name = "Balance of Terror";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void APlayersGameAdmitsTheSaga(int seats) =>
        CardPlayability.RefusedIn([Name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheChaptersDestroyThenExileTwoSeparateTargetsAndReturnOnlyTheCard(int seats)
    {
        using var game = NewGame(seats);
        var artifact = game.Place(game.Bob, "Ornithopter");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var creature = ScenarioKit.Steal(game, game.Bob, game.Alice, "Elvish Visionary");
        await game.ResolveAsync();
        var aura = await ScenarioKit.Cast(game, game.Alice, "Holy Strength", "W", creature);
        await game.ResolveAsync();
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, equipment.Abilities.OfType<IActivatedAbility>().Single(), creature)).Should().BeTrue();
        await game.ResolveAsync();
        creature.Attachments.Should().BeEquivalentTo(new[] { aura, equipment });
        var drawn = game.Place(game.Bob, "Forest", ZoneType.Library);
        var before = creature.Ref;
        using (game.Game.EnterScope()) CountersService.Add(creature, CounterType.PlusOnePlusOne, 1);
        await ScenarioKit.Cast(game, game.Alice, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        var token = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.IsToken);
        var saga = await Cast(game, artifact);
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        ChapterSagaGame.Lore(saga).Should().Be(1);

        game.Script(game.Alice).QueueTriggerOrder(chapters => chapters.OrderBy(chapter =>
            (seats == 2 ? 1 : -1) * ((SagaChapter)chapter.Condition).Number).ToArray());
        game.Script(game.Alice).QueueTargets([creature]);
        game.Script(game.Alice).QueueTargets([token]);
        var moves = game.Record<CardMovedEvent>();
        ChapterSagaGame.Change(game, saga, 2);
        await CounterAbilityGame.PutPending(game, game.Alice);
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(chapter => chapter.Condition)
            .Should().BeEquivalentTo(new[] { new SagaChapter(2), new SagaChapter(3) });
        game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which.Condition
            .Should().Be(new SagaChapter(seats == 2 ? 3 : 2));
        game.Script(game.Alice).TargetRequestsSeen.TakeLast(2).Should().OnlyContain(request =>
            !request.LegalCandidates.Contains(saga) && request.LegalCandidates.Contains(creature)
                && request.LegalCandidates.Contains(token));
        saga.IsPresentOnBattlefield.Should().BeTrue();
        await game.ResolveAsync();

        moves.Where(move => move.ToZone == ZoneType.Exile || move.Card == saga)
            .Select(move => move.Card).Should().Equal(token, creature, saga);
        creature.Zone.Should().Be(ZoneType.Exile);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        equipment.IsPresentOnBattlefield.Should().BeTrue();
        equipment.AttachedTo.Should().BeNull();
        saga.Zone.Should().Be(ZoneType.Graveyard);

        await game.BeginStepAsync(StepStateType.End);
        creature.IsPresentOnBattlefield.Should().BeTrue();
        creature.Controller.Should().BeSameAs(game.Bob);
        creature.Ref.Should().NotBe(before);
        creature.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        creature.Attachments.Should().BeEmpty();
        drawn.Zone.Should().Be(ZoneType.Hand);
        moves.Should().NotContain(move => move.Card == token && move.ToZone == ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheAnnouncedChaptersRecheckControlAndTheTargetIncarnation(int seats)
    {
        using var game = NewGame(seats);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Forest");
        var saga = await Cast(game);
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);
        ChapterSagaGame.Change(game, saga, 2);
        await CounterAbilityGame.PutPending(game, game.Alice);
        using (game.Game.EnterScope()) first.ChangeController(game.Bob);
        game.Leave(second, ZoneType.Hand);
        await game.EnterAsync(game.Alice, second);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);

        moves.Should().NotContain(move => move.ToZone == ZoneType.Exile);
        first.Controller.Should().BeSameAs(game.Bob);
        second.IsPresentOnBattlefield.Should().BeTrue();
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ATargetWhoseOwnerLeavesBeforeResolutionIsGone()
    {
        using var game = NewGame(4);
        var forest = ScenarioKit.Steal(game, game.Carol, game.Alice, "Forest");
        var saga = await Cast(game);
        game.Script(game.Alice).QueueTargets([forest]);
        ChapterSagaGame.Change(game, saga, 1);
        await CounterAbilityGame.PutPending(game, game.Alice);
        game.Services.Stack.Count.Should().Be(1);
        var moves = game.Record<CardMovedEvent>();

        var departed = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departed;
        await game.BeginStepAsync(StepStateType.End);

        game.Carol.HasLost.Should().BeTrue();
        forest.IsPresentOnBattlefield.Should().BeFalse();
        moves.Should().NotContain(move => move.Card == forest && move.ToZone == ZoneType.Exile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EmptyChoicesStillStackAndRecrossingTheFinalThresholdTriggersAgain(int seats)
    {
        using var game = NewGame(seats);
        var target = game.Place(game.Alice, "Forest");
        var artifact = game.Place(game.Bob, "Ornithopter");
        var saga = await Cast(game);
        artifact.IsPresentOnBattlefield.Should().BeTrue();

        game.Script(game.Alice).QueueTargets([]);
        game.Script(game.Alice).QueueTargets([]);
        ChapterSagaGame.Change(game, saga, 2);
        await CounterAbilityGame.PutPending(game, game.Alice);
        game.Services.Stack.Count.Should().Be(2);
        using (game.Game.EnterScope()) CountersService.Remove(saga, CounterType.Lore, 1);
        await game.ResolveAsync();
        saga.IsPresentOnBattlefield.Should().BeTrue();
        target.IsPresentOnBattlefield.Should().BeTrue();

        game.Script(game.Alice).QueueTargets([target]);
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Exile);
        saga.Zone.Should().Be(ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        target.IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASagaCopyUsesItsOwnControllerAndTheOriginalsChapterOutlivesIt(int seats)
    {
        using var game = NewGame(seats);
        var original = await Cast(game);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();
        game.Script(game.Bob).QueueTargets([]);
        await game.ResolveAsync();
        ChapterSagaGame.Lore(copy).Should().Be(1);

        var island = game.Place(game.Bob, "Island");
        var forest = game.Place(game.Alice, "Forest");
        using (game.Game.EnterScope()) original.ChangeController(game.Bob);
        game.Script(game.Bob).QueueTargets([island]);
        ChapterSagaGame.Change(game, original, 1);
        await CounterAbilityGame.PutPending(game, game.Bob);
        game.Script(game.Bob).TargetRequestsSeen.Last().LegalCandidates
            .Should().Contain(island).And.Contain(copy).And.NotContain(original).And.NotContain(forest);
        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", original);
        await game.ResolveAsync();
        original.Zone.Should().Be(ZoneType.Graveyard);
        island.Zone.Should().Be(ZoneType.Exile);

        var swamp = game.Place(game.Bob, "Swamp");
        game.Script(game.Bob).QueueTargets([]);
        ChapterSagaGame.Change(game, copy, 1);
        var cloneRequestCount = game.Script(game.Bob).TargetRequestsSeen.Count;
        await CounterAbilityGame.PutPending(game, game.Bob);
        var cloneRequest = game.Script(game.Bob).TargetRequestsSeen[cloneRequestCount];
        cloneRequest.LegalCandidates.Should().Contain(swamp).And.NotContain(copy);
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);
        copy.IsPresentOnBattlefield.Should().BeTrue();
        island.IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DelayedReturnAsksAReadAheadSagasOwnerForTheChapter(int seats)
    {
        using var game = NewGame(seats);
        var war = (Permanent)game.Place(game.Bob, "The Elder Dragon War");
        using (game.Game.EnterScope()) war.ChangeController(game.Alice);
        var before = war.Ref;
        var saga = await Cast(game);
        game.Script(game.Alice).QueueTargets([war]);
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();
        war.Zone.Should().Be(ZoneType.Exile);

        game.Script(game.Bob).QueueMode(2);
        await game.BeginStepAsync(StepStateType.End);

        war.Ref.Should().NotBe(before);
        war.Controller.Should().BeSameAs(game.Bob);
        ChapterSagaGame.Tokens(game.Bob, "Dragon").Should().ContainSingle();
        war.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task BothBotsTakeWorthwhileTargetsAndDeclineTheRest(bool clientBot, int seats, bool locked)
    {
        using var game = NewGame(seats);
        var own = game.Place(game.Alice, "Ornithopter");
        var foe = locked ? game.Place(game.Bob, "Sol Ring") : null;
        var creature = game.Place(game.Alice, "Elvish Visionary");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        await ScenarioKit.Cast(game, game.Alice, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Plains");
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        var saga = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        await game.ResolveAsync();
        saga.IsPresentOnBattlefield.Should().BeTrue();
        if (foe is not null) foe.Zone.Should().Be(ZoneType.Graveyard);
        own.IsPresentOnBattlefield.Should().BeTrue();

        var moves = game.Record<CardMovedEvent>();
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Exile);

        var bear = game.Place(game.Alice, "Grizzly Bears");
        Card? aura = null;
        if (locked)
        {
            game.SetTurn(game.Bob);
            aura = await ScenarioKit.Cast(game, game.Bob, "Pacifism", "1W", bear);
            await game.ResolveAsync();
            game.SetTurn(game.Alice);
        }
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();
        var exiled = moves.Where(move => move.ToZone == ZoneType.Exile).Select(move => move.Card);
        var expected = locked ? new[] { creature, bear } : [creature];
        exiled.Should().Equal(expected);
        if (aura is not null) aura.Zone.Should().Be(ZoneType.Graveyard);
        saga.Zone.Should().Be(ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        creature.IsPresentOnBattlefield.Should().BeTrue();
        bear.IsPresentOnBattlefield.Should().BeTrue();
    }

    // The one shared choice also serves the entry and landfall lines that exile until the end step.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task BothBotsReturnTheMostValuableEntryOfTwo(bool clientBot, int seats)
    {
        using var game = NewGame(seats);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var small = game.Place(game.Alice, "Elvish Visionary");
        var large = game.Place(game.Alice, "Mulldrifter");
        await game.ResolveAsync();
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        game.Enter(game.Alice, "Skyskipper Duo");
        await game.ResolveAsync();

        large.Zone.Should().Be(ZoneType.Exile);
        small.IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClientBotStillSavesACreatureUnderThreat(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Chief Kyle, Transporter Tech");
        var bear = game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", bear);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", seed: 1));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Exile);
        await game.BeginStepAsync(StepStateType.End);
        bear.IsPresentOnBattlefield.Should().BeTrue();
    }

    // CR 715.4: a countered final chapter has left the stack too.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredFinalChapterExilesNothingAndEndsTheSaga(int seats)
    {
        using var game = NewGame(seats);
        var forest = game.Place(game.Alice, "Forest");
        var saga = await Cast(game);
        game.Script(game.Alice).QueueTargets([]);
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();
        game.Script(game.Alice).QueueTargets([forest]);
        ChapterSagaGame.Change(game, saga, 1);
        await CounterAbilityGame.PutPending(game, game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", (object)game.Services.Stack.TargetableOnStack()[^1]);
        saga.IsPresentOnBattlefield.Should().BeTrue();

        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Graveyard);
        forest.IsPresentOnBattlefield.Should().BeTrue();
    }

    // CR 715.3a: another Saga of the same name returns as a new object, whose first chapter triggers again.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondCopyReturnsWithOneLoreCounterBesideAnotherReturn(int seats)
    {
        using var game = NewGame(seats);
        var forest = game.Place(game.Alice, "Forest");
        var first = await Cast(game);
        game.Script(game.Alice).QueueTargets([]);
        ChapterSagaGame.Change(game, first, 1);
        await game.ResolveAsync();
        var second = await Cast(game);
        var ring = game.Place(game.Bob, "Sol Ring");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([forest]);
        ChapterSagaGame.Change(game, second, 2);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Exile);
        forest.Zone.Should().Be(ZoneType.Exile);
        second.Zone.Should().Be(ZoneType.Graveyard);

        game.Script(game.Alice).QueueTargets([ring]);
        await game.BeginStepAsync(StepStateType.End);

        forest.IsPresentOnBattlefield.Should().BeTrue();
        ChapterSagaGame.Lore(first).Should().Be(1);
        ring.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static TestGame NewGame(int seats)
    {
        var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task<Permanent> Cast(TestGame game, params object[] targets)
    {
        var saga = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        game.Script(game.Alice).QueueTargets(targets);
        (await game.CastAsync(game.Alice, saga)).Should().BeTrue();
        await game.ResolveAsync();
        return saga;
    }
}
