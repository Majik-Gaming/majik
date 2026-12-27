using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.88: what a player does with a rebound spell beyond the plain second cast.</summary>
public sealed class ReboundRulingsInAGameTests
{
    /// <summary>CR 608.2g: the offer ignores the timing of the card's type.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASorceryIsCastInTheUpkeep(int seats)
    {
        var table = Create(seats, "Distortion Strike", ["Island", "Grizzly Bears"]);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Distortion Strike");
        var bear = (Creature)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bear.InstanceId);
        var powers = new List<(int Turn, int Power)>();
        table.Observe = _ =>
        {
            if (table.AliceTurn && facade.CurrentPhase == StepStateType.Draw) powers.Add((facade.CurrentTurn, bear.Power));
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 2 * seats + 1);

        Assert.Empty(table.Problems);
        Assert.Contains((seats + 1, 3), powers);
        Assert.DoesNotContain((2 * seats + 1, 3), powers);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Single(Offers(table, "Distortion Strike"));
    }

    /// <summary>CR 702.88a: a card that has no legal target at the upkeep is offered then or never.</summary>
    [Fact]
    public async Task ACardThatCannotBeCastAtTheUpkeepStaysExiled()
    {
        var table = Create(2, "Ephemerate", ["Plains", "Grizzly Bears"]);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Ephemerate");
        var bear = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.Upkeep && facade.CurrentTurn == 2)
                facade.Game.Services.Zones.MoveCard(bear, ZoneType.Battlefield, ZoneType.Hand);
            if (e.StepType == StepStateType.Draw && facade.CurrentTurn == 3)
                facade.Game.Services.Zones.MoveCard(bear, ZoneType.Hand, ZoneType.Battlefield);
        });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 7);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Empty(Offers(table, "Ephemerate"));
    }

    /// <summary>CR 616.1: the spell's controller chooses between rebound and an opponent's Rest in Peace.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCasterChoosesBetweenReboundAndRestInPeace(bool rebound)
    {
        var table = Create(2, "Staggershock", ["Mountain", "Mountain", "Mountain"], new Seat(Battlefield: ["Rest in Peace"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Staggershock");
        table.PreferTargets.Add(table.Bob.Id);
        var asked = new List<PromptDto>();
        table.ModeAnswer = rebound ? 0 : 1;
        table.Observe = p =>
        {
            if (p.ModeOptions is not { Count: > 0 }) return;
            asked.Add(p);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.Equal(table.Alice.Id, Assert.Single(asked).PlayerId);
        Assert.Equal(rebound ? 1 : 0, Offers(table, "Staggershock").Count());
        Assert.Equal(rebound ? 16 : 18, table.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    /// <summary>CR 702.88a: a free cast from the hand is a cast from the hand.</summary>
    [Fact]
    public async Task ACastFromTheHandWithoutPayingRebounds()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Staggershock", ZoneType.Hand);
        var free = game.Place(game.Alice, "Electrodominance", ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");
        var script = game.Script(game.Alice);
        script.QueueX(3);
        script.QueueFromHand(card);
        Assert.True(await game.CastAsync(game.Alice, free, game.Bob, game.Carol));
        await game.ResolveAsync();

        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Single(Delayed(game));
    }

    /// <summary>CR 702.88a: only a cast from the hand rebounds.</summary>
    [Fact]
    public async Task ACastFromExileOrTheGraveyardDoesNotRebound()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Mountain", "Mountain", "Mountain", "Mountain"]));
        var alice = game.Alice;
        var flashed = game.Place(alice, "Staggershock", ZoneType.Graveyard);
        var played = game.Place(alice, "Staggershock", ZoneType.Library);
        alice.Zones.Library.RemoveCard(played);
        alice.Zones.Library.InsertCardAt(0, played);
        var impulse = game.Place(alice, "Reckless Impulse", ZoneType.Hand);
        var past = game.Place(alice, "Past in Flames", ZoneType.Hand);
        game.AddMana(alice, "1R");
        Assert.True(await game.CastAsync(alice, impulse));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, played.Zone);
        game.AddMana(alice, "2R");
        Assert.True(await game.CastAsync(alice, played, game.Bob));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, played.Zone);
        game.AddMana(alice, "3R");
        Assert.True(await game.CastAsync(alice, past));
        await game.ResolveAsync();
        var way = Assert.Single(CastOptions.Candidates(alice, game.Context(alice)), option => option.Card == flashed);
        game.AddMana(alice, "2R");
        game.Script(alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(alice, new PriorityAction.CastSpell(flashed, [], AlternativeCost: way.Alternative)));
        await game.ResolveAsync();

        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, flashed.Zone);
        Assert.Empty(Delayed(game));
    }

    /// <summary>CR 603.7b: the upkeep the spell resolves in isn't the next one.</summary>
    [Fact]
    public async Task ASpellCastInItsControllersUpkeepWaitsForTheNextOne()
    {
        var table = Create(2, "Staggershock", ["Mountain", "Mountain", "Mountain"]);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Staggershock");
        table.PreferTargets.Add(table.Bob.Id);
        var life = new Dictionary<int, int>();
        table.Observe = _ => life[facade.CurrentTurn] = table.Bob.LifeTotal;
        await table.RunAsync(table.InStep(StepStateType.Upkeep, () => LiveTable.Cast(spell)), maxTurns: 5);

        Assert.Empty(table.Problems);
        Assert.Equal(18, life[1]);
        Assert.Equal(18, life[2]);
        Assert.Equal(16, life[3]);
        Assert.Equal(16, life[5]);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    /// <summary>CR 113.7a, 603.7: a copy of the game takes the trigger from the stack.</summary>
    [Fact]
    public async Task AForkWithTheTriggerOnTheStackCastsItsOwnCard()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Staggershock", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, card, game.Bob));
        await game.ResolveAsync();
        game.SetTurn(game.Alice, StepStateType.Upkeep, turn: 5);
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, game.Alice));
        await Families.CounterAbilityGame.PutPending(game, game.Alice);
        Assert.Single(game.Services.Stack.GetAll());

        var fork = SandboxGame.From(game.Players, new GameRandom(5), _ => new ScriptedAgent
        {
            PlainAnswers = true,
            OtherOptionalAnswer = () => true,
            OtherTargets = r => [r.LegalCandidates.OfType<Player>().Last()],
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[card.InstanceId].Zone);
        Assert.Equal(18, fork.Game.Players[3].LifeTotal);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Equal(20, game.Players[3].LifeTotal);

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    /// <summary>CR 709.3: the player chooses a half of a split card again.</summary>
    [Fact]
    public async Task ASplitCardIsOfferedByItsHalves()
    {
        using var game = FourSeats();
        var card = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        card.AddAbility(new KeywordAbility("Rebound", card, game.Alice));
        var first = game.Place(game.Bob, "Sol Ring");
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.CastAsync(game.Alice, card, first));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
        var second = game.Place(game.Bob, "Sol Ring");
        game.SetTurn(game.Alice, StepStateType.Untap, turn: 5);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([second]);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    /// <summary>CR 101.2, 608.2g: an effect that limits the player's casts is asked at the offer.</summary>
    [Theory]
    [InlineData("Eidolon of Rhetoric", ZoneType.Graveyard)]
    [InlineData("Teferi, Time Raveler", ZoneType.Exile)]
    public async Task AProhibitionAppliesToTheOffer(string name, ZoneType end)
    {
        var table = Create(2, "Staggershock", ["Mountain", "Mountain", "Mountain"], new Seat(Battlefield: [name]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Staggershock");
        table.PreferTargets.Add(table.Bob.Id);
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), maxTurns: 5);
        Assert.Empty(table.Problems);
        Assert.Equal(end, spell.Zone);
    }

    /// <summary>CR 701.6a: the second cast is an ordinary spell.</summary>
    [Fact]
    public async Task TheSecondCastCanBeCountered()
    {
        var table = Create(2, "Staggershock", ["Mountain", "Mountain", "Mountain"], new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Staggershock");
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        table.PreferTargets.Add(table.Bob.Id);
        var done = false;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)), _ =>
        {
            if (done || facade.CurrentTurn != 3 || spell.Zone != ZoneType.Stack) return null;
            done = true;
            table.PreferTargets.Clear();
            table.PreferTargets.Add(spell.InstanceId);
            return LiveTable.Cast(counter);
        }, maxTurns: 5);
        Assert.Empty(table.Problems);
        Assert.True(done);
        Assert.Equal(18, table.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Single(Offers(table, "Staggershock"));
    }

    /// <summary>The bots judge the second cast on the board of the upkeep.</summary>
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task ABotDeclinesACastThatOnlyHelpsAnOpponent(string strategy)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Distortion Strike", ZoneType.Hand);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, card, bear));
        await game.ResolveAsync();
        game.Leave(bear, ZoneType.Graveyard);
        var theirs = (Creature)game.Place(game.Bob, "Hill Giant");
        game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Burn", 1, strategy));
        game.SetTurn(game.Alice, turn: 3);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(3, theirs.Power);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Empty(Delayed(game));
    }

    private static TestGame FourSeats() => new(carol: new TestSeat(), dave: new TestSeat());

    private static IEnumerable<DelayedTriggeredAbility> Delayed(TestGame game) =>
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
            .Where(ability => ability.Program is TriggerProgram.ReboundProgram);

    private static LiveTable Create(int seats, string card, string[] battlefield, Seat? opponent = null)
    {
        var alice = new Seat(Hand: [card], Battlefield: battlefield);
        return seats == 2 ? LiveTable.Create(alice, opponent ?? new Seat())
            : LiveTable.Create(alice, opponent ?? new Seat(), new Seat(), new Seat());
    }

    private static IEnumerable<PromptDto> Offers(LiveTable table, string card) =>
        table.Prompts.Where(p => p.YesNoView?.Question == $"Cast {card} without paying its mana cost?");
}
