using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("When the bot pays for each kind of bonus until end of turn, which no line family plays")]
public sealed class KickedEntryInAGameTests
{
    private const string Champion = "Blood-Sport Champion";
    private const string DrawSource = "Citanul Woodreaders";
    private const string Deathtouch = "Deathtouch";

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheChampionGrantsDeathtouchToYourOtherCreaturesOnlyWhenKicked(int seats, bool kicked)
    {
        using var game = Seats(seats);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var enemy = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var source = (Permanent)game.Place(game.Alice, Champion, ZoneType.Hand);

        await KickedConditionGame.Cast(game, game.Alice, (Card)source, kicked);
        await ResolveTop(game);
        Assert.Equal(kicked ? 1 : 0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.True(source.HasEffectiveKeyword(Deathtouch));
        Assert.Equal(kicked, ally.HasEffectiveKeyword(Deathtouch));
        Assert.False(enemy.HasEffectiveKeyword(Deathtouch));

        await game.RunTurnAsync(game.Alice);
        Assert.False(ally.HasEffectiveKeyword(Deathtouch)); // CR 514.2
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EnteringWithoutACastOrAsAPermanentCopyDoesNotKick(int seats)
    {
        using var game = Seats(seats);
        var source = (Card)game.Place(game.Alice, DrawSource, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        var original = await KickedConditionGame.Enter(game, game.Alice, InHand(game));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        var other = game.Players[^1];
        var before = other.Zones.Hand.GetCards().Count();
        using (game.Game.EnterScope())
        {
            var copy = Assert.Single(TokenFactory.CreateCopies(original, other, zones: game.Services.Zones));
            Assert.False(copy.WasKicked); // CR 707.2
        }

        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(before, other.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2, "blink")]
    [InlineData(4, "blink")]
    [InlineData(2, "gone")]
    [InlineData(4, "gone")]
    [InlineData(2, "stolen")]
    [InlineData(4, "stolen")]
    public async Task TheWaitingAbilityUsesItsOriginalObjectAndController(int seats, string response)
    {
        using var game = Seats(seats);
        var source = await KickedConditionGame.Enter(game, game.Alice, InHand(game));
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        var other = game.Players[^1];
        var otherHand = other.Zones.Hand.GetCards().Count();

        var responded = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            if (response == "stolen") source.ChangeController(other);
            else game.Leave(source, ZoneType.Exile);
            if (response == "blink")
            {
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                Assert.False(source.WasKicked); // CR 400.7, 702.33d
            }

            responded = true;
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
        Assert.True(responded);
        Assert.Equal(hand + 2, game.Alice.Zones.Hand.GetCards().Count());
        Assert.Equal(otherHand, other.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheSpellCopyKeepsTheKickerChoice(int seats, bool kicked)
    {
        using var game = Seats(seats);
        await KickedConditionGame.Cast(game, game.Alice, InHand(game), kicked);
        var other = game.Players[^1];
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, other);
        await ResolveTop(game);

        var copy = Assert.Single(other.Zones.Battlefield.GetCards().OfType<Permanent>());
        Assert.True(copy.IsToken);
        Assert.Equal(kicked, copy.WasKicked); // CR 707.10
        Assert.Equal(kicked ? 1 : 0, game.Services.Triggers.PendingCount);
        var before = other.Zones.Hand.GetCards().Count();
        await game.ResolveAsync();
        Assert.Equal(before + (kicked ? 2 : 0), other.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheKickedTokenIsRememberedAfterItLeaves(int seats)
    {
        using var game = Seats(seats);
        var other = game.Players[^1];
        var copy = await KickedConditionGame.Enter(game, game.Alice, InHand(game), other);
        Assert.True(copy.IsToken);
        var hand = other.Zones.Hand.GetCards().Count();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(copy, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        Assert.NotEqual(ZoneType.Battlefield, copy.Zone);
        Assert.Equal(hand + 2, other.Zones.Hand.GetCards().Count()); // CR 608.2h
    }

    /// <summary>CR 118.9d, 702.33a. A spell cast without paying its mana cost may still be kicked, for the kicker's mana.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeCastCanStillPayTheKicker(bool kicked)
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Bloodbraid Elf"], Battlefield: [.. Enumerable.Repeat("Forest", 6), "Mountain"],
                Library: [.. Enumerable.Repeat(DrawSource, 20)], Wastes: 0), new Seat());
        table.KeepOpeningHands = true;
        table.ModeAnswer = kicked ? 1 : 0;
        var elf = table.In(table.Alice, ZoneType.Hand, "Bloodbraid Elf");
        var hand = 0;
        await table.RunAsync(table.InMain(
            () => { hand = table.Alice.Zones.Hand.GetCards().Count(); return LiveTable.Cast(elf); },
            () =>
            {
                Assert.Equal(hand - 1 + (kicked ? 2 : 0), table.Alice.Zones.Hand.GetCards().Count());
                Assert.Equal(kicked ? 7 : 4, table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.IsTapped));
                hand = -1;
                return null;
            }));

        Assert.Empty(table.Problems);
        Assert.Equal(-1, hand);
        Assert.Equal(kicked, Assert.Single(table.Alice.Zones.Battlefield.GetCards().OfType<Card>(), card => card.Name == DrawSource).WasKicked);
    }

    [Fact]
    public async Task FourKickedEntriesWaitingTogetherUseApnapOrder()
    {
        using var game = Seats(4);
        await KickedConditionGame.Cast(game, game.Alice, InHand(game), kicked: true);
        var original = game.Services.Stack.Top!;
        using (game.Game.EnterScope())
            foreach (var player in game.Players.Skip(1))
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, player);
        foreach (var _ in game.Players) await ResolveTop(game);

        Assert.Equal(4, game.Services.Triggers.PendingCount);
        var baseline = game.Players.Select(player => player.Zones.Hand.GetCards().Count()).ToArray();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Equal(game.Players, game.Services.Stack.GetAll().Cast<TriggeredAbility>().Select(item => item.Controller));
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
        Assert.Equal(baseline.Select(n => n + 2), game.Players.Select(player => player.Zones.Hand.GetCards().Count()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkKeepsTheWaitingAbilityAfterItsSourceLeft(int seats)
    {
        using var game = Seats(seats);
        var source = await KickedConditionGame.Enter(game, game.Alice, InHand(game));
        SandboxGame? first = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Leave(source, ZoneType.Exile);
            first = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            return PriorityAction.Pass;
        });
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        await game.ResolveAsync();

        Assert.NotNull(first);
        Assert.True(first.State.IsComplete);
        var second = SandboxGame.From(first.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        foreach (var fork in new[] { first, second })
        {
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(hand + 2, fork.State.Players[0].Zones.Hand.GetCards().Count());
        }
        Assert.Equal(hand + 2, game.Alice.Zones.Hand.GetCards().Count());
    }

    [Fact]
    public async Task ConcedingWithTheTriggerWaitingRemovesIt()
    {
        using var game = Seats(4);
        var card = InHand(game);
        var other = game.Players[^1];
        await KickedConditionGame.Enter(game, game.Alice, card);
        var drawn = game.Record<CardDrawnEvent>();
        var departure = Task.CompletedTask;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            departure = game.Game.ConcedeWhenNextChecked(game.Alice);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
        await departure;

        Assert.False(game.Alice.IsInGame);
        Assert.True(other.IsInGame);
        Assert.Empty(drawn);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task UnofferedMultikickerRemainsRefused(int times)
    {
        using var game = Seats(2);
        var source = (Card)game.Place(game.Alice, "Everflowing Chalice", ZoneType.Hand);
        var cost = new MultikickerAltCostProbe().BuildAdditionalCost(source, times)!;
        game.AddMana(game.Alice, $"{{{2 * times}}}");
        // The engine refuses this cast through its regular entry point before it can pay the rider (#4859).
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(source, [], AdditionalCosts: [cost])));
        Assert.Equal(ZoneType.Hand, source.Zone);
        Assert.False(source.WasKicked);
        Assert.Equal(0, source.TimesKicked);
    }

    [Theory]
    [InlineData("Kicker {1}", "When this creature dies, if it was kicked, draw two cards.")]
    [InlineData("Kicker {1}", "Whenever another creature enters, if it was kicked, draw two cards.")]
    [InlineData("Multikicker {1}", "When this creature enters, if it was kicked, draw two cards.")]
    [InlineData("Kicker {U} and/or {B}", "When this creature enters, if it was kicked with its {U} kicker, draw two cards.")]
    [InlineData("Kicker {U} and/or {B}", "When this creature enters, if it was kicked, draw two cards.")]
    [InlineData("Kicker {X}", "When this creature enters, if it was kicked, draw two cards.")]
    [InlineData("Flying", "When this creature enters, if it was kicked, draw two cards.")]
    public void OtherEventsOrCostsStayUnread(string cost, string line)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = cost + "\n" + line };
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _));
    }

    [Theory]
    [InlineData(2, 4, true, true)]
    [InlineData(4, 4, true, true)]
    [InlineData(2, 4, false, false)]
    [InlineData(4, 2, true, false)]
    public async Task BotPaysOnlyAnAffordableKickerWithAUsefulEffect(int seats, int lands, bool hasAlly, bool kicked)
    {
        using var game = Seats(seats);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1)));
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Swamp");
        if (hasAlly) game.Place(game.Alice, "Grizzly Bears");
        var source = (Card)game.Place(game.Alice, Champion, ZoneType.Hand);

        game.SetTurn(game.Alice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(kicked, source.WasKicked);
    }

    /// <summary>A bonus that ends at cleanup (CR 514.2) is bought only for a creature that can still use it: an untapped one
    /// before combat, or the entrant itself with haste (CR 302.6).</summary>
    [Theory]
    [InlineData(Champion, "ready", true)]
    [InlineData(Champion, "tapped", false)]
    [InlineData(Champion, "after combat", false)]
    [InlineData("Bog Badger", "ready", true)]
    [InlineData("Bog Badger", "alone", false)]
    [InlineData("Kor Aeronaut", "ready", true)]
    [InlineData("Kor Aeronaut", "tapped", false)]
    [InlineData("Scorch Rider", "alone", true)]
    [InlineData("Scorch Rider", "after combat", false)]
    [InlineData("Yavimaya Iconoclast", "alone", true)]
    [InlineData("Goblin Bushwhacker", "alone", true)]
    [InlineData("Goblin Bushwhacker", "after combat", false)]
    public async Task BotBuysATurnsBonusOnlyForACreatureThatCanUseIt(string name, string board, bool kicked)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1)));
            if (board != "alone" && game.Place(game.Alice, "Grizzly Bears") is Permanent ally && board == "tapped") ally.Tap();
            var source = (Card)game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice, board == "after combat" ? StepStateType.PostCombatMain : StepStateType.PreCombatMain);
            game.AddMana(game.Alice, "{W}{W}{W}{W}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}");

            await game.ResolveAsync();

            Assert.Equal(ZoneType.Battlefield, source.Zone);
            Assert.Equal(kicked, source.WasKicked);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotKicksARecursionTriggerOnlyWithACandidateInItsGraveyard(bool hasCandidate)
    {
        using var game = Seats(4);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1)));
        var source = (Card)game.Place(game.Alice, "Nullpriest of Oblivion", ZoneType.Hand);
        var candidate = hasCandidate ? game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard) : null;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{B}{B}{B}{B}{B}{B}");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(hasCandidate, source.WasKicked);
        if (candidate is not null) Assert.Equal(ZoneType.Battlefield, candidate.Zone);
    }

    [Fact]
    public async Task CheckingTheKickerOfAWaitingFiringAllocatesNothing()
    {
        using var game = Seats(4);
        var source = await KickedConditionGame.Enter(game, game.Alice, InHand(game));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Leave(source, ZoneType.Exile);
            var met = true;
            var bytes = AllocationMeasurement.MinimumBytes(() =>
            {
                for (var i = 0; i < 100; i++) met &= firing.CanBePutOnStack();
            });

            Assert.True(met);
            Assert.Equal(0, bytes);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
    }

    private static Card InHand(TestGame game) => (Card)game.Place(game.Alice, DrawSource, ZoneType.Hand);

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
    }

    private static TestGame Seats(int count)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return count == 2 ? new TestGame(alice: Seat(), bob: Seat())
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
    }
}
