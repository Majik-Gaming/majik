using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Item 355933058: the argument that a condition of the product may be asked of any pair of event and instruction, played.
/// Each condition row's words are true and true, false at the event, true and then false, and false and then true, with the
/// source under its owner and under another player (CR 603.4, 603.3a, 109.5).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TriggerConditionsInAGameTests
{
    internal const string SourceName = "Fixture Source";

    public enum When
    {
        Both,
        NotAtTheEvent,
        NotOnResolution,
        OnlyOnResolution,
    }

    public static TheoryData<string, string, When> Cases()
    {
        var data = new TheoryData<string, string, When>();
        foreach (var condition in TriggerConditionGame.All.Where(row => !row.HasDedicatedGame))
        foreach (var text in condition.Texts)
        foreach (var when in Enum.GetValues<When>())
            // "No other creatures" turns true by leaving, which every seat below plays.
            if ((when != When.NotOnResolution || condition.CanBecomeFalse)
                && (when != When.OnlyOnResolution || condition.CanBecomeTrue)) data.Add(condition.Id, text, when);
        return data;
    }

    [Fact]
    public void EveryConditionRowHasAGame() =>
        Assert.Equal(TriggerProduct.Conditions.Select(row => row.Id), TriggerConditionGame.All.Select(game => game.Id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheWordsAreARowsConditionAndClaimed(string condition, string text, When when)
    {
        _ = when;
        var frame = TriggerProductGame.Frame("At the beginning of your end step", $"if {text}, you gain 1 life");

        Assert.NotNull(frame.If);
        Assert.Equal(condition, TriggerProduct.ConditionOf(frame.If)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task TheConditionIsAskedAtTheEventAndOnResolution(string condition, string text, When when)
    {
        var played = TriggerConditionGame.All.Single(row => row.Id == condition);
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats, played);
            await Play(game, game.Alice, game.Alice, played, text, when);
        }
    }

    // CR 603.3a, 109.5: the source is Alice's card and Bob controls it; "you" is Bob both times.
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task YouIsTheControllerOfTheAbility(string condition, string text, When when)
    {
        var played = TriggerConditionGame.All.Single(row => row.Id == condition);
        using var game = Seats(4, played);
        await Play(game, game.Alice, game.Bob, played, text, when);
    }

    // CR 603.4: a fork made while the ability waits asks its own board.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AForkAsksItsOwnBoard(bool meetsInTheFork)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));
        Source(game, game.Alice, game.Alice, "At the beginning of your end step", "if you control an artifact, you gain 1 life");
        var relic = game.Place(game.Alice, "Darksteel Relic");
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            fork = Fork(game);
            game.Leave((Permanent)relic, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);
        var life = game.Alice.LifeTotal;
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(life, game.Alice.LifeTotal);

        var copy = fork!.State.PlayerFor(game.Alice);
        var twice = Fork(fork);
        var again = twice.State.PlayerFor(copy);
        foreach (var (board, you) in new[] { (fork, copy), (twice, again) })
        {
            var held = you.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == "Darksteel Relic");
            var before = you.LifeTotal;
            using (board.Driver.Open())
            {
                if (!meetsInTheFork)
                    await board.Game.Services.Zones.MoveCardAsync(held, ZoneType.Battlefield, ZoneType.Graveyard,
                        ResolutionContext.For(you, null, null, chosenTargets: null));
                await board.Driver.PriorityRoundAsync();
            }

            Assert.Equal(before + (meetsInTheFork ? 1 : 0), you.LifeTotal);
        }

        static SandboxGame Fork(object of) => of switch
        {
            TestGame live => SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                live.Services.Stack, live.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared),
            SandboxGame sandbox => SandboxGame.From(sandbox.State.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, sandbox.Game.Services.Stack, sandbox.Game.Services.TurnState,
                Majik.Core.CardData.EmbeddedCardRepository.Shared),
            _ => throw new ArgumentOutOfRangeException(nameof(of)),
        };
    }

    // Two sources, three artifacts: the first to resolve destroys one, so the second's condition is false (CR 603.4).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneResolutionMakesTheOtherAbilitysConditionFalse(int seats)
    {
        using var game = Seats(seats, null);
        const string words = "if you control three or more artifacts, destroy target artifact";
        Source(game, game.Alice, game.Alice, "At the beginning of your end step", words);
        Source(game, game.Alice, game.Alice, "At the beginning of your end step", words);
        var relics = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Darksteel Relic")).ToArray();
        var targets = relics.Select(relic => game.Place(game.Bob, "Ornithopter")).ToArray();
        game.Script(game.Alice).QueueTargets([targets[0]]);
        game.Script(game.Alice).QueueTargets([relics[0]]);
        game.SetTurn(game.Alice);

        await game.RunTurnAsync(game.Alice);

        var destroyed = new[] { targets[0], relics[0] }.Count(card => card.Zone == ZoneType.Graveyard);
        Assert.Equal(1, destroyed);
    }

    // CR 603.6a: the permanent that entered counts toward the condition of its own entry.
    [Fact]
    public async Task TheEntrantCountsTowardTheConditionOfItsOwnEntry()
    {
        using var game = Seats(4, null);
        Source(game, game.Alice, game.Alice, "Whenever another creature you control enters",
            "if you control another creature, you gain 1 life");
        var life = game.Alice.LifeTotal;

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        Assert.Equal(life + 1, game.Alice.LifeTotal);
    }

    // CR 603.5: a "may" that fails its condition asks nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMayOfAFailedConditionAsksNothing(bool met)
    {
        using var game = Seats(4, null);
        Source(game, game.Alice, game.Alice, "At the beginning of your end step",
            "if you control an artifact, you may draw a card");
        var relic = (Permanent)game.Place(game.Alice, "Darksteel Relic");
        // A question with no answer queued throws.
        if (met) game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            if (!met) game.Leave(relic, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);

        var hand = game.Alice.Zones.Hand.GetCards().Count();

        await game.RunTurnAsync(game.Alice);

        // The turn's own draw, and the card of the ability.
        Assert.Equal(hand + (met ? 2 : 1), game.Alice.Zones.Hand.GetCards().Count());
    }

    // CR 800.4a: the owner of a stolen source leaves with its card; the ability's controller is asked and gains the life.
    [Fact]
    public async Task TheSourcesOwnerConcedesWhileTheAbilityWaits()
    {
        using var game = Seats(4, null);
        Source(game, game.Alice, game.Bob, "At the beginning of your end step", "if you control an artifact, you gain 1 life");
        game.Place(game.Bob, "Darksteel Relic");
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, priority =>
        {
            _ = game.Game.ConcedeWhenNextChecked(game.Alice);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Bob);
        var life = game.Bob.LifeTotal;

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(life + 1, game.Bob.LifeTotal);
    }

    // The source leaves with the ability on the stack: "another" permanent is still there, and a source that returned is
    // another one (CR 400.7, 113.7a, 608.2h).
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ASourceThatLeftLeavesTheOtherPermanent(bool returns, bool other)
    {
        using var game = Seats(4, null);
        var source = Source(game, game.Alice, game.Alice, "At the beginning of your end step",
            "if you control another creature, you gain 1 life");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.Leave(source, ZoneType.Graveyard);
            if (!other) game.Leave(bears, ZoneType.Graveyard);
            if (returns)
                using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);
        var life = game.Alice.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        // With the other creature gone, a returned source is itself another creature (CR 400.7).
        Assert.Equal(life + (other || returns ? 1 : 0), game.Alice.LifeTotal);
    }

    // A past blocking event requires history beyond the creature's status when it left (CR 509.1h, 603.10a).
    [Theory]
    [InlineData("Whenever another creature you control dies")]
    [InlineData("When this creature dies")]
    [InlineData("Whenever another creature you control leaves the battlefield")]
    public void DeparturesDoNotReadBlockingHistory(string head) => Assert.True(
        TriggerProductGame.TryFrame(head, "if it was blocked this turn, you gain 1 life") is not { } frame
        || TriggeredLineFamily.ProofOf(frame) is null);

    // What is no row's condition, and an "if" that is no intervening one, are not claimed.
    [Theory]
    [InlineData("if this creature is equipped, you gain 1 life")]
    [InlineData("if its power is 4 or greater, you gain 1 life")]
    [InlineData("you gain 1 life if you control an artifact")]
    [InlineData("if you control an artifact, you gain 2 life instead")]
    public void OtherWordsAreNotClaimed(string words) => Assert.True(
        TriggerProductGame.TryFrame("At the beginning of your end step", words) is not { } frame
        || TriggeredLineFamily.ProofOf(frame) is null);

    private static TestGame Seats(int seats, TriggerConditionGame? condition)
    {
        TestSeat Seat() => condition?.Seat() ?? new(Deck: ScenarioKit.Library);
        var format = condition?.Format ?? GameFormat.Modern;
        return seats == 2 ? new TestGame(alice: Seat(), bob: Seat(), format: format)
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat(), format: format);
    }

    private static Permanent Source(TestGame game, Player owner, Player you, string head, string words)
    {
        var card = CardDefinition.Creature(SourceName, "", 2, 8).WithAbility(TriggerProductGame.Frame(head, words));
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
        if (owner != you) source.ChangeController(you);
        return source;
    }

    // The condition holds at the end step, or not, and then turns over while the ability waits there.
    private static async Task Play(TestGame game, Player owner, Player you, TriggerConditionGame condition, string text,
        When when)
    {
        var source = Source(game, owner, you, "At the beginning of your end step", $"if {text}, you gain 1 life");
        var atTheEvent = when is When.Both or When.NotOnResolution;
        var onResolution = when is When.Both or When.OnlyOnResolution;
        // Every player but "you" meets it where "you" do not: the ability never asks them.
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            condition.Set(game, you, text, atTheEvent);
            return PriorityAction.Pass;
        });
        bool? stacked = null;
        int life = 0;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            stacked = game.Services.Stack.GetAll().Any(item => item is TriggeredAbility ability && ability.Source == source);
            if (onResolution != atTheEvent) condition.Set(game, you, text, onResolution);
            life = you.LifeTotal;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(atTheEvent, stacked);
        Assert.Equal(life + (atTheEvent && onResolution ? 1 : 0), you.LifeTotal);
    }
}
