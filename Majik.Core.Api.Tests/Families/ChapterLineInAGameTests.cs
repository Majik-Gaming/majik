using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ChapterSagaGame;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The chapter frame and its family in real games of generated Sagas, and the claims of the reading. The games of the
/// claimed pool cards are each card's own (<c>ElderDragonWarInAGameTests</c>).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ChapterLineFamily.FamilyName, ReadAheadFamily.FamilyName)]
public sealed class ChapterLineInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ChapterLineFamily.FamilyName);

    [Fact]
    public void AChapterLineIsClaimedOnceAndPrintsBack()
    {
        var card = Row(Chapters);
        var readers = FamilyRegistry.LineFamilies;

        foreach (var line in PrintedLines.Of(card).Where(l => l.Number > 0))
        {
            var reading = readers.Select(f => (f.Name, Reading: f.Read(card, line))).Should()
                .ContainSingle(r => r.Reading != null).Which.Reading!;
            reading.Family.Should().Be(ChapterLineFamily.FamilyName);
            reading.Parameters.Should().NotContain(",", "a citation parameter holds no comma");
            Family.TryRender(reading).Should().Be(line.Text);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("I, II — Create a 1/1 white Soldier creature token.", "I+II;create a 1/1 white Soldier creature token")]
    [InlineData("III — Create a 4/4 red Dragon creature token with flying.",
        "III;create a 4/4 red Dragon creature token with flying")]
    public void TheParametersAreTheChaptersAndTheEffect(string line, string parameters) =>
        Family.ParametersOf(Row(line), line).Should().Be(parameters);

    // CR 201.5: the reading holds the words the line calls its Saga by, exactly when it has them.
    [Fact]
    public void AReadingWithoutTheSagasWordsDoesNotPrint()
    {
        static LineReading ReadLast(string text)
        {
            var card = Row(text);
            return Family.Read(card, PrintedLines.Of(card)[^1])!;
        }

        var damage = ReadLast(ChapterDamageInAGameTests.Fire);
        damage.Self.Should().Be("This Saga");
        Family.TryRender(damage).Should().Be(ChapterDamageInAGameTests.Fire);
        Family.TryRender(damage with { Self = null }).Should().BeNull();
        Grammar.Engine.ReadAbilitySyntax<ChapterDef>(ChapterDamageInAGameTests.Fire, Row(ChapterDamageInAGameTests.Fire), out _)!
            .PrintedReference.Should().Be("This Saga", "the chapter a card is built with has them too");

        var loot = ReadLast(ChapterDiscardInAGameTests.Loot);
        Family.TryRender(loot).Should().Be(ChapterDiscardInAGameTests.Loot);
        Family.TryRender(loot with { Self = "This Saga" }).Should().BeNull();
    }

    [Theory]
    [InlineData("I — Choose one —\n• Create a 1/1 white Soldier creature token.\n• You gain 3 life.")]
    [InlineData("I — Create a 1/1 white Soldier creature token with \"{T}: Add {W}.\"")]
    [InlineData("I — Venture into the dungeon.")]
    [InlineData("I — Target creature gets +1/+1 until end of turn.")]
    [InlineData("I — This Saga deals 2 damage to each creature.")]
    [InlineData("I — This Saga deals 2 damage to each creature and each player.")]
    [InlineData("I — This Saga deals 2 damage to each creature and each planeswalker and each opponent.")]
    [InlineData("I — Alpha Strike — Create a 1/1 white Soldier creature token.")]
    public void AModalQuotedUnprovedOrNamedChapterIsNotClaimed(string text)
    {
        var card = Row(text);
        PrintedLines.Of(card).Where(l => l.Number > 0).Select(line => Family.Read(card, line)).Should().OnlyContain(r => r == null);
        DefinitionGenerator.Generate(card).Card.Should().BeNull();
    }

    [Fact]
    public void ASagaCreatureAndASagaOnAnotherLayoutAreNotClaimed()
    {
        var line = "I — Create a 1/1 white Soldier creature token.";
        var creature = new CardEntity
        {
            Name = "Creature Chronicle", TypeLine = "Enchantment Creature — Saga Beast", Layout = "saga",
            Power = "2", Toughness = "2", OracleText = line,
        };
        var transform = new CardEntity { Name = "Flip Chronicle", TypeLine = "Enchantment — Saga", Layout = "transform", OracleText = line };

        Family.ParametersOf(creature, line).Should().BeNull();
        Family.ParametersOf(transform, line).Should().BeNull();
    }

    // Its chapters are hand-written bodies, so a proof of the line as data is not a proof of the card.
    [Fact]
    public void ASagaWithHandWrittenChaptersIsNotClaimed()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("The Huntsman's Redemption")!;
        const string line = "I — Create a 3/3 green Beast creature token.";
        PrintedLines.Of(card).Should().Contain(l => l.RecordText == line);

        Family.ParametersOf(card, line).Should().BeNull();
        Family.ParametersOf(Row(card.OracleText!), line).Should().NotBeNull("only the hand-written body keeps it unread");
    }

    [Fact]
    public void AOneFaceSagaIsGeneratedAndItsBytesAreStable()
    {
        var card = Row(Lines(("I, II", Soldiers), ("III", Dragons)));
        var first = DefinitionGenerator.Generate(card);
        var second = DefinitionGenerator.Generate(Row(card.OracleText!));

        first.Refusals.Should().BeEmpty();
        var bytes = DefinitionSource.WriteBytes(first.Card!);
        bytes.Should().Equal(DefinitionSource.WriteBytes(second.Card!));
        System.Text.Encoding.UTF8.GetString(bytes).Should().Contain("new ChapterDef(Seq.Of(1, 2)");
    }

    [Fact]
    public void AReadAheadSagaIsGenerated()
    {
        var result = DefinitionGenerator.Generate(Row("Read ahead\n" + Chapters));

        result.Refusals.Should().BeEmpty();
        System.Text.Encoding.UTF8.GetString(DefinitionSource.WriteBytes(result.Card!))
            .Should().Contain("new ReadAheadDef()");
    }

    // CR 714.2, 714.3, 714.4: I on entry, II and III on the next two turns, then sacrificed after III resolves.
    [Fact]
    public async Task AGeneratedSagaRunsItsChaptersAndIsSacrificed()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);

        var saga = await Cast(game, game.Alice, Chapters);
        Army(game.Alice).Should().Be((1, 0, 0));
        Lore(saga).Should().Be(1);

        await game.RunTurnAsync(game.Alice, turn: 2);
        Army(game.Alice).Should().Be((1, 1, 0));
        saga.Zone.Should().Be(ZoneType.Battlefield);

        await game.RunTurnAsync(game.Alice, turn: 3);
        Army(game.Alice).Should().Be((1, 1, 1));
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ASharedLineRunsOnceAtOneAndOnceAtTwoCounters()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await Cast(game, game.Alice, Lines(("I, II", Soldiers), ("III", Dragons)));
        Army(game.Alice).Should().Be((1, 0, 0));

        await game.RunTurnAsync(game.Alice, turn: 2);

        Army(game.Alice).Should().Be((2, 0, 0));
        saga.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 500.7, 714.3: an extra turn has its own counter and chapter.
    [Fact]
    public async Task AnExtraTurnHasItsOwnCounterAndChapter()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await Cast(game, game.Alice, Chapters);
        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 2);

        saga.Zone.Should().Be(ZoneType.Graveyard);
        Army(game.Alice).Should().Be((1, 1, 1));
    }

    // CR 714.2: from one to two counters by proliferate triggers II.
    [Fact]
    public async Task ProliferateCrossesTheNextChapter()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await Cast(game, game.Alice, Chapters);
        game.Script(game.Alice).QueueChoice(all => [.. all.Where(o => ReferenceEquals(o, saga))]);

        await ScenarioKit.Cast(game, game.Alice, "Steady Progress", "2U");
        await game.ResolveAsync();

        Lore(saga).Should().Be(2);
        Army(game.Alice).Should().Be((1, 1, 0));
    }

    // CR 714.2: a counter past the final chapter's count triggers nothing.
    [Fact]
    public async Task ACounterPastTheFinalChapterTriggersNothing()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await Enter(game, game.Alice, Lines(("I", Soldiers)));
        Change(game, saga, 1);

        await game.ResolveAsync();

        Army(game.Alice).Soldiers.Should().Be(1);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.3b: two counters at once from none trigger both chapters, and the controller orders them.
    [Theory]
    [InlineData(false, "Wolf")]
    [InlineData(true, "Soldier")]
    public async Task TwoCountersAtOnceTriggerBothChaptersAndTheControllerOrdersThem(bool secondFirst, string first)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var saga = Build(Chapters, game.Alice);
        var chapters = saga.EffectiveAbilities.OfType<ITriggeredAbility>().ToList();
        // The order the abilities go onto the stack: the last one put there resolves first.
        game.Script(game.Alice).QueueTriggerOrder(secondFirst ? [chapters[1], chapters[0]] : [chapters[0], chapters[1]]);
        var entered = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card is Permanent { IsToken: true } token && e.ToZone == ZoneType.Battlefield) entered.Add(token.Name);
        });

        await game.EnterAsync(game.Alice, saga);
        await game.ResolveAsync();

        Lore(saga).Should().Be(2);
        entered.Should().HaveCount(4);
        entered[0].Should().StartWith(first);
    }

    // CR 714.4: a counter removed in response to the final chapter stops the sacrifice; it triggers again when it returns.
    [Fact]
    public async Task ALoreCounterRemovedUnderTheFinalChapterDelaysTheSacrifice()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await Enter(game, game.Alice, Chapters);
        await game.ResolveAsync();
        Change(game, saga, 1);
        await game.ResolveAsync();
        Change(game, saga, 1);
        using (game.Game.EnterScope()) Majik.Core.Services.CountersService.Remove(saga, CounterType.Lore, 1);
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Battlefield);
        Army(game.Alice).Dragons.Should().Be(1, "chapter III resolved");

        Change(game, saga, 1);
        await game.ResolveAsync();

        Army(game.Alice).Dragons.Should().Be(2, "it triggers again");
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 714.4: a countered final chapter has left the stack, so the Saga is sacrificed.
    [Fact]
    public async Task ACounteredFinalChapterStillSacrificesTheSaga()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await Enter(game, game.Alice, Lines(("I", Soldiers)));
        var counter = game.Place(game.Alice, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain,
            context =>
        {
            game.Script(game.Alice).QueueTargets([context.Stack!.Top!]);
            return new PriorityAction.CastSpell(counter, []);
        });

        await game.ResolveAsync();

        counter.Zone.Should().Be(ZoneType.Graveyard,
            string.Join(";", game.Script(game.Alice).ActionsReversed));
        Army(game.Alice).Soldiers.Should().Be(0, "the chapter was countered");
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 305.7, 714.3, 714.4: a land with the generated chapters under Blood Moon loses them: no counter on a turn and
    // no sacrifice.
    [Fact]
    public async Task ASagaThatLosesItsAbilitiesGetsNoCounterAndIsNotSacrificed()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        var land = CardDefinition.Land("Chronicle of the Test").WithType(CardType.Enchantment).WithSubtypes(CardSubtype.Saga);
        foreach (var chapter in Definition(Chapters).Faces[0].Abilities) land.WithAbility(chapter);
        var saga = (Permanent)DefinitionBuild.Build(land.Build(), game.Alice);
        await game.EnterAsync(game.Alice, saga);
        await game.ResolveAsync();
        Lore(saga).Should().Be(1);
        await game.EnterAsync(game.Bob, "Blood Moon");

        await game.RunTurnAsync(game.Alice, turn: 2);

        saga.SagaState!.FinalChapter.Should().Be(0);
        Lore(saga).Should().Be(1);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        Army(game.Alice).Should().Be((1, 0, 0));
    }

    // CR 400.7: the Saga is returned and cast again with II on the stack; II still resolves, the new object starts at I.
    [Fact]
    public async Task ASagaReturnedToHandStartsAgainAndItsWaitingChapterStillResolves()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await Cast(game, game.Alice, Chapters);
        var boomerang = game.Place(game.Alice, "Boomerang", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        Change(game, saga, 1);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain,
            _ =>
        {
            game.Script(game.Alice).QueueTargets([saga]);
            return new PriorityAction.CastSpell(boomerang, []);
        });

        await game.ResolveAsync();

        boomerang.Zone.Should().Be(ZoneType.Graveyard,
            string.Join(";", game.Script(game.Alice).ActionsReversed));
        saga.Zone.Should().Be(ZoneType.Hand);
        Army(game.Alice).Should().Be((1, 1, 0), "chapter II resolved after its Saga left");

        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, saga)).Should().BeTrue();
        await game.ResolveAsync();
        Lore(saga).Should().Be(1);
        Army(game.Alice).Should().Be((2, 1, 0));
    }

    // CR 800.4a: the controller concedes with a chapter on the stack; the Saga and the chapter leave.
    [Fact]
    public async Task ConcedingWithAChapterOnTheStackRemovesTheSagaAndTheChapter()
    {
        using var table = new PlacedTable(Chapters, seats: 3);
        await table.StartAsync();

        await table.Facade.ConcedeAsync(table.Facade.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await table.Read();

        next.PlayerId.Should().NotBe(table.Facade.Alice.Id, "the game goes on for the others");
        table.Facade.LiveStack.GetAll().Should().BeEmpty();
        table.Saga.Zone.Should().NotBe(ZoneType.Battlefield);
        Army(table.Facade.Alice).Soldiers.Should().Be(0);
    }

    // The chapter on the stack is there again after a save and a replay.
    [Fact]
    public async Task AChapterOnTheStackSurvivesSaveAndReplay()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(PlacedTable.Seed));
        using var table = new PlacedTable(Chapters, seats: 2);
        await table.StartAsync();
        var live = table.Facade;
        var fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(PlacedTable.Seed));
        using var replay = await GameFacade.FromSnapshot(saved,
            () => new PlacedTable(Chapters, seats: 2).Facade, _ => { }, default).WaitAsync(HangGuard.Bound);

        replay.LiveStack.Count.Should().Be(1);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount).Should().Be(fingerprint);
    }

    [Fact]
    public async Task AChapterOnTheStackResolvesInAForkOfTheGame()
    {
        using var table = new PlacedTable(Chapters, seats: 2);
        await table.StartAsync();
        var live = table.Facade;

        var fork = SandboxGame.From(live.Seats, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true }, live.Game.Services.Stack,
            live.Game.Services.TurnState, live.Game.Services.Cards);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        Army(fork.Game.PlayersAsSetUp[0]).Soldiers.Should().Be(1, "the fork resolves the chapter");
    }
}
