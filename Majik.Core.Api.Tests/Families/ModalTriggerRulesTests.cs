using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the announcement of a modal trigger fixes, and what its resolution may still change
/// (CR 603.3c–d, 608.2b–c, 700.2, 707.10).</summary>
public sealed class ModalTriggerRulesTests
{
    /// <summary>Every header with the numbers of modes it lets a player choose (CR 700.2d).</summary>
    [Theory]
    [InlineData("choose one", 2, 1, 1)]
    [InlineData("choose up to one", 2, 0, 1)]
    [InlineData("choose one or both", 2, 1, 2)]
    [InlineData("choose one or more", 2, 1, 2)]
    [InlineData("choose one or more", 3, 1, 3)]
    [InlineData("choose two", 3, 2, 2)]
    public async Task TheHeaderBoundsHowManyModesAreChosen(string header, int modes, int min, int max)
    {
        var definition = Fixture(header, "You gain 1 life.", "You gain 2 life.", modes == 3 ? "You gain 4 life." : null);
        using var game = Table(2);
        var log = new DecisionLog();
        log.Attach(game.Game);
        if (min == 1 && max == 1) game.Script(game.Alice).QueueMode(0);
        else game.Script(game.Alice).QueueModes([.. Enumerable.Range(0, max)]);
        await Enter(game, definition);
        await game.ResolveAsync();

        var asked = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>());
        Assert.Equal((min, max, modes), (asked.Min, asked.Max, asked.Options.Count));
        Assert.Equal(20 + (1 << max) - 1, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("choose one or both", 2)]
    [InlineData("choose two", 2)]
    [InlineData("choose one or more", 4)]
    public async Task ModesRunInPrintedOrderWhateverTheOrderOfTheChoice(string header, int seats)
    {
        var definition = Fixture(header, "You gain 1 life.", "You lose 2 life.",
            header == "choose one or both" ? null : "You gain 5 life.");
        using var game = Table(seats);
        var changes = game.Record<LifeChangedEvent>();
        game.Script(game.Alice).QueueModes(1, 0);
        await Enter(game, definition);
        await game.ResolveAsync();

        Assert.Equal(new[] { (20, 21), (21, 19) }, changes.Select(change => (change.PreviousLife, change.NewLife)));
    }

    /// <summary>CR 115.3: two modes are two uses of the word "target", so one creature may answer both.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoModesMayTakeTheSameCreature(int seats)
    {
        var definition = Fixture("choose one or both", "Put a +1/+1 counter on target creature.", "Tap target creature.");
        using var game = Table(seats);
        var bear = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        game.Script(game.Alice).QueueModes(1, 0);
        game.Script(game.Alice).QueueTargets([bear]);
        game.Script(game.Alice).QueueTargets([bear]);
        await Enter(game, definition);
        await game.ResolveAsync();

        Assert.Equal(1, bear.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(bear.IsTapped);
    }

    /// <summary>CR 608.2b: one illegal target leaves the other chosen modes; with every target illegal nothing
    /// happens, not even a chosen mode without a target.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatLeftStopsItsModeAndTheLastOneStopsTheAbility(bool onlyTarget)
    {
        var definition = Fixture("choose one or more", "Destroy target artifact.",
            onlyTarget ? "You gain 2 life." : "Tap target creature.", "You gain 7 life.");
        using var game = Table(2);
        var relic = game.Place(game.Bob, "Sol Ring");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueModes(1, 0);
        game.Script(game.Alice).QueueTargets([relic]);
        if (!onlyTarget) game.Script(game.Alice).QueueTargets([bear]);
        await Enter(game, definition);
        await Announce(game);
        Assert.False(game.Services.Stack.IsEmpty);
        game.Leave(relic, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(!onlyTarget, bear.IsTapped);
    }

    /// <summary>CR 603.3c: with fewer open modes than the header asks for, the ability leaves the stack unasked.</summary>
    [Fact]
    public async Task TooFewOpenModesAskNobody()
    {
        var definition = Fixture("choose two", "Destroy target artifact.", "Destroy target enchantment.", "You gain 7 life.");
        using var game = Table(2);
        var log = new DecisionLog();
        log.Attach(game.Game);
        await Enter(game, definition);
        await Announce(game);
        Assert.True(game.Services.Stack.IsEmpty);
        await game.ResolveAsync();

        Assert.DoesNotContain(log.Entries, entry => entry.Decision is ChooseOption);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    /// <summary>CR 707.10, 707.10c: a copy keeps the mode and may take another target of that mode.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyKeepsTheModeUnaskedAndMayTakeANewTarget(int seats)
    {
        using var game = Table(seats);
        var first = game.Place(game.Players[^1], "Grizzly Bears");
        var second = game.Place(game.Bob, "Hill Giant");
        var script = game.Script(game.Alice);
        script.QueueMode(1);
        script.QueueTargets([first]);
        var log = new DecisionLog();
        log.Attach(game.Game);
        await game.EnterAsync(game.Alice, "Aether Channeler");
        await Announce(game);
        script.QueueTargets([second]);
        script.QueueYesNo(true);
        using (game.Game.EnterScope())
        {
            var stack = game.Services.Stack;
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            var copy = await OntoTheStack.CopyTriggeredModeAsync(stack, original, game.Alice, game.Services.EventBus,
                game.Context(), AgentDecisions.Of(script));
            Assert.Equal(new[] { 1 }, copy.ModeOfEntry(stack.TopEntryId!.Value)!.Value.Choice);
        }
        await game.ResolveAsync();

        Assert.Single(log.Entries, entry => entry.Decision is ChooseOption);
        Assert.Equal((ZoneType.Hand, ZoneType.Hand), (first.Zone, second.Zone));
    }

    /// <summary>CR 101.4, 603.3b: the active player announces first, then the others in turn order.</summary>
    [Fact]
    public async Task EachControllerChoosesInTurnOrder()
    {
        using var game = Table(4);
        var momos = game.Players.Select(player => game.Place(player, "Momo, Playful Pet")).ToArray();
        game.SetTurn(game.Carol);
        foreach (var player in game.Players) game.Script(player).QueueMode(player == game.Bob ? 2 : 0);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Services.Zones.MoveCardsTo(momos.Select(momo => new ZoneMove(momo, ZoneType.Graveyard)).ToList());
        await game.ResolveAsync();

        Assert.Equal(["Carol", "Dave", "Alice", "Bob"],
            log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>().Select(asked => asked.For.Name));
        foreach (var player in game.Players)
            Assert.Equal(player != game.Bob, player.Zones.Battlefield.GetCards().Any(card => card.Name.Contains("Food")));
    }

    /// <summary>CR 110.2a, 111.7, 603.7c: the delayed return brings back the card, not a token, to the ability's
    /// controller, whether or not the Prince is still there.</summary>
    [Theory]
    [InlineData("normal")]
    [InlineData("token")]
    [InlineData("prince gone")]
    [InlineData("stolen")]
    public async Task CharmingPrinceReturnsACardItsControllerOwns(string board)
    {
        using var game = Table(4);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (board == "token") bear.MarkAsToken();
        if (board == "stolen") game.Services.Effects.Register(ControlEffects.Gain(bear, game.Bob));
        game.Place(game.Bob, "Hill Giant");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueTargets([bear]);
        var prince = await game.EnterAsync(game.Alice, "Charming Prince");
        await game.ResolveAsync();
        Assert.Equal([bear], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.NotEqual(ZoneType.Battlefield, bear.Zone);
        if (board == "prince gone") game.Leave(prince, ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        Assert.Equal(board != "token", game.Alice.Zones.Battlefield.GetCards().Any(card => card.Name == "Grizzly Bears"));
        if (board != "token") Assert.Same(game.Alice, bear.Controller);
    }

    /// <summary>CR 104.3a, 800.4a: a mode chosen just as the only target's owner leaves is closed, so the question
    /// is asked again with that mode's reason.</summary>
    [Fact]
    public async Task ADepartureDuringTheChoiceClosesTheModeAndAsksAgain()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Knight of Autumn"], Battlefield: ["Forest", "Plains", "Forest"]),
            new Seat(), new Seat(Battlefield: ["Glorious Anthem"]));
        using var facade = table.Facade;
        Task? departure = null;
        var offers = new List<bool[]>();
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions is not { } modes) return;
            offers.Add([.. modes.Select(mode => mode.IsChoosable)]);
            table.ModeAnswer = offers.Count == 1 ? 1 : 2;
            if (offers.Count > 1) return;
            var remote = facade.RemoteAgentOf(prompt.PlayerId);
            remote.BeforeAnswerPickupForTest = () =>
            {
                remote.BeforeAnswerPickupForTest = null;
                departure = facade.ConcedeAsync(table.Carol.Id);
                return Task.CompletedTask;
            };
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Knight of Autumn"))))
            .WaitAsync(HangGuard.Bound);
        await departure!.WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.True(table.Carol.HasLost);
        Assert.Equal(2, offers.Count);
        Assert.Equal([true, true, true], offers[0]);
        Assert.Equal([true, false, true], offers[1]);
        Assert.Equal(24, table.Alice.LifeTotal);
    }

    private static TestGame Table(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        return new(new TestSeat(), new TestSeat(), extra, dave: extra);
    }

    private static Task<bool> Announce(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
        game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

    private static CardDefinition Fixture(string header, string first, string second, string? third = null)
    {
        var card = new CardEntity
        {
            Name = "Modal fixture", TypeLine = "Creature", Layout = "normal", Power = "2", Toughness = "2",
            OracleText = $"When this creature enters, {header} —\n• {first}\n• {second}" + (third is null ? "" : $"\n• {third}"),
        };
        var family = new ModalTriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, Assert.Single(PrintedLines.Of(card), line => line.IsModal)));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.DefineOn(card, reading)!.Value));
        return CardDefinition.Creature(card.Name, "", 2, 2).WithAbility(frame).Build();
    }

    private static Task<Card> Enter(TestGame game, CardDefinition definition) =>
        game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
}
