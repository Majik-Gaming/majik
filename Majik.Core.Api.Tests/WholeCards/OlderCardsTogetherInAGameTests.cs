using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Costs;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Cards of different families that replaced hand-written ones, where one card's result is another's cost or event.</summary>
public sealed class OlderCardsTogetherInAGameTests(ITestOutputHelper output)
{
    // CR 702.90b, 701.34a, 704.5c. The bird adds the tenth poison counter the elf's damage left open.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ABotFinishesAPoisonedPlayerByProliferating(int seats, bool client)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var foe = game.Players[^1];
        var elf = (Permanent)game.Place(game.Alice, "Glistener Elf");
        var bird = (Permanent)game.Place(game.Alice, "Thrummingbird");
        var shrunk = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        theirs.Tap();
        shrunk.Tap();
        shrunk.Counters.Add(CounterType.MinusOneMinusOne);
        theirs.Counters.Add(CounterType.MinusOneMinusOne);
        foe.AddPoisonCounters(8);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(elf, foe), new(bird, foe)]));
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => game.SetAgent(game.Alice, Bot(game.Alice, client)));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(10, foe.PoisonCounters);
        Assert.True(foe.HasLost);
        Assert.Equal(1, shrunk.Counters.Count(CounterType.MinusOneMinusOne));
        // A player who has lost takes their permanents along (CR 800.4a).
        if (seats == 4) Assert.Equal(2, theirs.Counters.Count(CounterType.MinusOneMinusOne));
    }

    // CR 120.3d, 701.34a, 704.5f. Infect's own counters on a creature, then one more of each.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ACreatureShrunkByInfectDiesToTheNextProliferate(int seats, bool client)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var foe = game.Players[^1];
        var crusader = (Permanent)game.Place(game.Alice, "Phyrexian Crusader");
        game.Place(game.Alice, "Contagion Clasp");
        var wall = (Permanent)game.Place(foe, "Centaur Courser");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(crusader, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(wall, crusader)]));
        // First strike: the courser is 1/1 when it strikes back, and stays alive.
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(2, wall.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(ZoneType.Battlefield, crusader.Zone);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "4");

        var bot = Bot(game.Alice, client);
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is PriorityAction.PlayLand)
        {
            Assert.True(await game.ActAsync(game.Alice, action));
            action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        }
        Assert.IsType<PriorityAction.ActivateAbility>(action);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, wall.Zone);
    }

    // A token given up for proliferate wins the game at nine poison; nothing better can happen to it.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ABotGivesATokenToTheThroneForTheTenthPoisonCounter(int seats, bool client)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var throne = (Permanent)game.Place(game.Alice, "Throne of Geth");
        var clue = Token(game, PredefinedToken.Clue);
        foe.AddPoisonCounters(9);
        game.SetTurn(game.Alice, turn: 3);
        var bot = Bot(game.Alice, client);
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        output.WriteLine($"{seats} {client}: {action}");
        var chosen = Assert.IsType<PriorityAction.ActivateAbility>(action);
        Assert.True(await game.ActAsync(game.Alice, chosen));
        await game.ResolveAsync();

        Assert.True(foe.HasLost);
        Assert.Equal(ZoneType.Battlefield, throne.Zone);
        Assert.NotEqual(ZoneType.Battlefield, clue.Zone);
    }

    // CR 701.34a, 704.5c: at nine poison counters the mana or the card spent on proliferating wins the game.
    [Theory]
    [InlineData("Karn's Bastion", true)]
    [InlineData("Karn's Bastion", false)]
    [InlineData("Contentious Plan", true)]
    [InlineData("Contentious Plan", false)]
    public async Task BothBotsProliferateForTheTenthPoisonCounter(string name, bool client)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var foe = game.Players[^1];
        game.Place(game.Alice, name, name == "Karn's Bastion" ? ZoneType.Battlefield : ZoneType.Hand);
        foe.AddPoisonCounters(9);
        game.SetTurn(game.Alice, turn: 3);
        if (name == "Karn's Bastion") game.AddMana(game.Alice, "4");
        else for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        var bot = Bot(game.Alice, client);
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.True(await game.ActAsync(game.Alice, action), $"{action}");
        await game.ResolveAsync();

        Assert.True(foe.HasLost, $"{action}");
    }

    // CR 513.1, 701.34a. Atraxa's own trigger follows the poison the elf dealt that turn.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AtraxaFinishesWhatInfectBegan(int seats, bool client)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var foe = game.Players[^1];
        game.Place(game.Alice, "Atraxa, Praetors' Voice");
        var elf = (Permanent)game.Place(game.Alice, "Glistener Elf");
        foe.AddPoisonCounters(8);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(elf, foe)]));
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => game.SetAgent(game.Alice, Bot(game.Alice, client)));

        await game.RunTurnAsync(game.Alice);

        Assert.True(foe.HasLost);
    }

    // CR 608.2c, 702.35a: the discarded card is cast only after the command has done everything it says.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KolaghansCommandGivesItsVictimAMadnessCast(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var giant = game.Place(game.Alice, "Hill Giant");
        var altar = game.Place(foe, "Krark-Clan Ironworks");
        var dark = game.Place(foe, "Dark Withering", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(foe, "B");
        game.Script(foe).QueueMode(0);
        game.Script(foe).OtherTargets = _ => [giant];
        ZoneType? altarAtCast = null;
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card == dark) altarAtCast = altar.Zone;
        });
        game.Script(game.Alice).QueueModes([1, 2]);
        await ScenarioKit.Cast(game, game.Alice, "Kolaghan's Command", "1BR", foe, altar);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, altarAtCast);
        Assert.Equal(ZoneType.Graveyard, giant.Zone);
        Assert.Equal(ZoneType.Graveyard, dark.Zone);
    }

    // CR 701.20e, 701.23, 701.25a: the others learn the card only when the surveil puts it into the graveyard.
    [Fact]
    public async Task OnlyItsPlayerSeesTheTutoredCardUntilItIsInTheGraveyard()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Vampiric Tutor", "Consider"], Battlefield: ["Swamp", "Island"], Library: ["Lightning Bolt"]),
            new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        table.SurveilToGraveyard = true;
        var bolt = table.In(table.Alice, ZoneType.Library, "Lightning Bolt");
        table.PreferTargets.Add(bolt.InstanceId);
        int hidden = 0, open = 0;
        table.Observe = prompt =>
        {
            foreach (var seat in facade.Seats.Where(seat => seat != table.Alice))
            {
                var seen = System.Text.Json.JsonSerializer.Serialize(facade.GetStateFor(seat.Id)).Contains("Lightning Bolt", StringComparison.Ordinal);
                Assert.Equal(bolt.Zone == ZoneType.Graveyard, seen);
                if (seen) open++;
                else hidden++;
            }
            if (prompt.PlayerId != table.Alice.Id && bolt.Zone == ZoneType.Library)
                Assert.DoesNotContain("Lightning Bolt", System.Text.Json.JsonSerializer.Serialize(prompt), StringComparison.Ordinal);
        };

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Vampiric Tutor")),
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Consider"))), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.True(hidden > 0 && open > 0);
    }

    // CR 800.4a: the exiled card and the waiting ability leave with their owner, and the others play on.
    [Fact]
    public async Task APlayerCanLeaveWithTheMadnessOfferOpen()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Dark Withering"], Battlefield: ["The Underworld Cookbook", "Swamp"]),
            new Seat(Battlefield: ["Hill Giant"]), new Seat(Battlefield: ["Roiling Vortex"]), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var book = table.In(table.Alice, ZoneType.Battlefield, "The Underworld Cookbook");
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        var food = book.Abilities.OfType<ActivatedAbility>().First(Foodful);
        Task? conceded = null;
        table.CancelPrompt = prompt =>
        {
            if (conceded is not null || prompt.ModeOptions?.Any(option => option.Text.Contains("for Madness", StringComparison.Ordinal)) != true)
                return false;
            conceded = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(book.InstanceId, food.Id)), maxTurns: 2)
            .WaitAsync(HangGuard.Bound);

        Assert.NotNull(conceded);
        await conceded.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(table.Alice.HasLost);
        Assert.True(table.BobHadATurn);
        Assert.Equal(ZoneType.Battlefield, giant.Zone);
        Assert.Equal(0, table.StackCount);
    }

    // The fork carries infect's counters and the waiting proliferate.
    [Fact]
    public async Task AForkFinishesTheProliferateThatFollowedInfect()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var foe = game.Players[^1];
        var elf = (Permanent)game.Place(game.Alice, "Glistener Elf");
        game.Place(game.Alice, "Evolution Sage");
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        foe.AddPoisonCounters(8);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(elf, foe)]));
        await game.RunTurnAsync(game.Alice);
        game.SetTurn(game.Alice, turn: 3);
        Assert.Equal(9, foe.PoisonCounters);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var fork = SandboxGame.From(game.Players, new GameRandom(3), _ => new HeuristicBotAgent(),
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.True(fork.State.PlayerFor(foe).HasLost);
        Assert.False(foe.HasLost);
        game.Script(game.Alice).QueueChoice(options => options);
        await game.ResolveAsync();
        Assert.True(foe.HasLost);
    }

    public static TheoryData<string, string, string, int> TokenPrices() => new()
    {
        { "Krark-Clan Ironworks", "Clue", "{C}{C}", 2 },
        { "Krark-Clan Ironworks", "Food", "{2}", 4 },
        { "Krark-Clan Ironworks", "Treasure", "{2}", 4 },
        { "Phyrexian Altar", "Spirit", "{U}", 2 },
        { "Ashnod's Altar", "Spirit", "{C}{C}", 4 },
    };

    // CR 111.7, 601.2g, 701.21a. A named source gives up the token; an answer that names nothing never does.
    [Theory]
    [MemberData(nameof(TokenPrices))]
    public async Task ATokenPaysForManaOnlyWhenItsPlayerOffersIt(string outlet, string kind, string cost, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = game.Place(game.Alice, outlet);
        var token = kind == "Spirit" ? Spirit(game, game.Alice) : Token(game, PredefinedToken.Named(kind)!);
        if (kind == "Treasure") token.Tap();
        game.SetTurn(game.Alice, turn: 2);
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);
        var died = game.Record<PermanentSacrificedEvent>();

        Assert.True(TestPayments.CanPayCast(game.Alice, spell));
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, spell));
        Assert.Empty(died);
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, token.Zone);

        game.Script(game.Alice).QueueChoice(options => [token]);
        game.Script(game.Alice).QueueMana(request => PaymentAnswerFor(request, source, token));
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Same(token, Assert.Single(died).SacrificedCard);
        Assert.NotEqual(ZoneType.Battlefield, token.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    public static TheoryData<string, string, string, string> ChosenMaterial() => new()
    {
        { "Phyrexian Altar", "Hill Giant", "Runeclaw Bear", "Glistener Elf" },
        { "Krark-Clan Ironworks", "Memnite", "Ornithopter", "Mind Stone" },
        { "Springleaf Drum", "Hill Giant", "Runeclaw Bear", "Glistener Elf" },
    };

    // CR 601.2g-h. The save is taken with the question "which permanent?" open; its replay asks again and takes another answer.
    [Theory]
    [MemberData(nameof(ChosenMaterial))]
    public async Task ASaveInTheMiddleOfPayingWithAPermanentAsksAgain(string outlet, string first, string second, string spell)
    {
        const int seed = 31;
        LiveTable Position() => LiveTable.Create(new Seat(Hand: [spell], Battlefield: [outlet, first, second]), new Seat(), new Seat(), new Seat());
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var original = table.Facade;
        table.Seed = seed;
        table.KeepOpeningHands = true;
        var source = table.In(table.Alice, ZoneType.Battlefield, outlet);
        var given = (Permanent)table.In(table.Alice, ZoneType.Battlefield, first);
        var kept = (Permanent)table.In(table.Alice, ZoneType.Battlefield, second);
        var card = table.In(table.Alice, ZoneType.Hand, spell);
        table.PreferTargets.Add(given.InstanceId);
        table.ManaAnswer = _ => new ChooseManaCommand([source.InstanceId]);
        bool Asks(PromptDto prompt) => prompt.ChoiceView is not null && prompt.Candidates?.Any(c => c.InstanceId == kept.InstanceId) == true;
        GameSnapshot? save = null;
        PromptDto? asked = null;
        table.Observe = prompt =>
        {
            if (!Asks(prompt)) return;
            Assert.Null(asked);
            asked = prompt;
            save = original.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(asked);
        bool Used(Permanent permanent) => permanent.Zone != ZoneType.Battlefield || permanent.IsTapped;
        Assert.Equal((ZoneType.Battlefield, true, false), (card.Zone, Used(given), Used(kept)));

        using var restoredIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            System.Text.Json.JsonSerializer.Deserialize<GameSnapshot>(System.Text.Json.JsonSerializer.Serialize(save))!,
            () => Position().Facade, facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        ICard Again(ICard one) => replay.Alice.Zones.Battlefield.CardsView.Concat(replay.Alice.Zones.Graveyard.CardsView)
            .Single(c => c.InstanceId == one.InstanceId);
        PromptDto open;
        do open = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (!Asks(open));
        Assert.Equal(asked.Candidates!.Select(c => c.InstanceId), open.Candidates!.Select(c => c.InstanceId));
        Assert.False(Used((Permanent)Again(given)) || Used((Permanent)Again(kept)));

        await replay.SubmitAsync(new ChoiceCommand(open.ChoiceView!.Kind, [kept.InstanceId]) { PlayerId = replay.Alice.Id }).WaitAsync(HangGuard.Bound);
        while (replay.Alice.Zones.Battlefield.CardsView.All(c => c.InstanceId != card.InstanceId))
        {
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal((false, true), (Used((Permanent)Again(given)), Used((Permanent)Again(kept))));
        Assert.True(replay.Alice.ManaPool.IsEmpty);
    }

    // CR 601.2g-h. A bot looks ahead from a copy while the question is open; neither game touches the other's permanents.
    [Theory]
    [MemberData(nameof(ChosenMaterial))]
    public async Task AForkInTheMiddleOfPayingWithAPermanentLeavesBothWhole(string outlet, string first, string second, string spell)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var source = game.Place(game.Alice, outlet);
        var given = (Permanent)game.Place(game.Alice, first);
        var kept = (Permanent)game.Place(game.Alice, second);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 2);
        SandboxGame? fork = null;
        game.Script(game.Alice).QueueManaFrom(source);
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Contains(kept, options);
            fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new HeuristicBotAgent(),
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            return [given];
        });

        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.NotNull(fork);
        Permanent Copy(Permanent one) => (Permanent)fork.State.CardMap[one.InstanceId];
        Assert.All(new[] { given, kept }, one => Assert.True(Copy(one).Zone == ZoneType.Battlefield && !Copy(one).IsTapped));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.True(given.Zone != ZoneType.Battlefield || given.IsTapped);
        Assert.Equal((ZoneType.Battlefield, false), (kept.Zone, kept.IsTapped));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    // CR 302.6, 701.26a. A token that arrived this turn can be tapped for another permanent's cost.
    [Theory]
    [InlineData("Springleaf Drum", 2)]
    [InlineData("Jaspera Sentinel", 4)]
    [InlineData("Holdout Settlement", 2)]
    [InlineData("Survivors' Encampment", 4)]
    public async Task AFreshTokenCanBeTappedForMana(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice, turn: 2);
        var token = Spirit(game, game.Alice);
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", "{U}"), ZoneType.Hand);
        game.Script(game.Alice).QueueMana(request => PaymentAnswerFor(request, source, token));

        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.True(source.IsTapped);
        Assert.True(token.IsTapped);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
    }

    // CR 701.23, 701.17a, 701.22, 701.25. The card a tutor puts on top is what the next look, draw or mill meets.
    [Theory]
    [InlineData("Mystical Tutor", "U", "Lightning Bolt", "Tome Scour")]
    [InlineData("Vampiric Tutor", "B", "Hill Giant", "Tome Scour")]
    [InlineData("Worldly Tutor", "G", "Hill Giant", "Opt")]
    [InlineData("Mystical Tutor", "U", "Lightning Bolt", "Consider")]
    [InlineData("Enlightened Tutor", "W", "Mind Stone", "Consider")]
    public async Task TheTutoredCardIsTheNextOneTouched(string tutor, string mana, string wanted, string next)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var stock = new TestSeat(Deck: ScenarioKit.Library);
            var extra = seats == 4 ? stock : null;
            using var game = new TestGame(stock, stock, extra, dave: extra, playersGame: true);
            var card = game.Place(game.Alice, wanted, ZoneType.Library);
            game.SetTurn(game.Alice);
            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c == card));
            var shown = game.Record<CardRevealedEvent>();
            await ScenarioKit.Cast(game, game.Alice, tutor, mana);
            await game.ResolveAsync();
            Assert.Same(card, game.Alice.Zones.Library.CardsView[0]);
            Assert.Equal(tutor == "Vampiric Tutor" ? 0 : 1, shown.Count);

            var user = next == "Tome Scour" ? game.Players[^1] : game.Alice;
            if (next == "Tome Scour")
            {
                game.SetTurn(user);
                await ScenarioKit.Cast(game, user, next, "U", game.Alice);
            }
            else
            {
                if (next == "Opt") game.Script(user).QueueScryDecision(new ScryAction.ScryDecision([], [card]));
                if (next == "Consider") game.Script(user).QueueSurveilDecision(new SurveilAction.SurveilDecision([card], []));
                await ScenarioKit.Cast(game, user, next, "U");
            }
            await game.ResolveAsync();

            Assert.Equal(next == "Opt" ? ZoneType.Hand : ZoneType.Graveyard, card.Zone);
            Assert.Equal(next == "Opt" ? 1 : next == "Consider" ? 1 : 0, game.Alice.Zones.Hand.Count);
        }
    }

    // CR 702.35a, 603.3b: the discarded card waits in exile; the Food comes later, with the ability itself.
    [Theory]
    [InlineData("Dark Withering", "B", true, 2)]
    [InlineData("Dark Withering", "B", false, 4)]
    [InlineData("Reckless Wurm", "2R", true, 4)]
    [InlineData("Reckless Wurm", "2R", false, 2)]
    public async Task TheCookbooksPriceCastsForMadnessBeforeTheFoodArrives(string name, string mana, bool cast, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var book = game.Place(game.Alice, "The Underworld Cookbook");
        var victim = game.Place(foe, "Hill Giant");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(foe);
        game.AddMana(game.Alice, mana);
        // The offer lists the cast first, then declining it.
        game.Script(game.Alice).QueueMode(cast ? 0 : 1);
        game.Script(game.Alice).OtherTargets = _ => [victim];
        var foodsAtCast = -1;
        game.Services.EventBus.Subscribe<SpellCastEvent>(_ => foodsAtCast = Foods(game));

        Assert.True(await game.ActivateAsync(game.Alice,
            book.Abilities.OfType<ActivatedAbility>().First(Foodful)));
        Assert.Equal(ZoneType.Exile, card.Zone);
        await game.ResolveAsync();

        Assert.Equal(1, Foods(game));
        Assert.Equal(cast ? 0 : -1, foodsAtCast);
        Assert.Equal(!cast || name == "Dark Withering" ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
        Assert.Equal(cast && name == "Dark Withering" ? ZoneType.Graveyard : ZoneType.Battlefield, victim.Zone);
    }

    // CR 608.2c, 603.3b: both are discarded as the charm resolves, and the player orders the two waiting abilities.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IzzetCharmDiscardsTwoMadnessCards(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island", "Island"]));
        var foe = game.Players[^1];
        var victim = game.Place(foe, "Hill Giant");
        var wurm = game.Place(game.Alice, "Reckless Wurm", ZoneType.Hand);
        var dark = game.Place(game.Alice, "Dark Withering", ZoneType.Hand);
        game.SetTurn(foe);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).OtherTargets = _ => [victim];
        game.Script(game.Alice).QueueChoice(_ => [wurm, dark]);
        var ordered = 0;
        game.Script(game.Alice).QueueTriggerOrder(waiting =>
        {
            ordered = waiting.Count;
            return waiting.Reverse().ToList();
        });
        game.AddMana(game.Alice, "2RB");
        var casts = game.Record<SpellCastEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Izzet Charm", "UR");
        await game.ResolveAsync();

        Assert.Equal(2, ordered);
        Assert.Equal(3, casts.Count);
        Assert.Equal(ZoneType.Battlefield, wurm.Zone);
        Assert.Equal(ZoneType.Graveyard, dark.Zone);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    // CR 118.9, 601.2h, 702.35a: a madness price is mana spent; a spell cast without paying isn't.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RoilingVortexSeesTheMadnessPriceAsPaid(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        game.Place(foe, "Roiling Vortex");
        var book = game.Place(game.Alice, "The Underworld Cookbook");
        var victim = game.Place(foe, "Hill Giant");
        game.Place(game.Alice, "Dark Withering", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).OtherTargets = _ => [victim];
        Assert.True(await game.ActivateAsync(game.Alice, book.Abilities.OfType<ActivatedAbility>().First(Foodful)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);

        var free = game.Place(game.Alice, "Reckless Wurm", ZoneType.Exile);
        ExilePlayPermission.Grant(free, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(offer => offer.Card == free).Cost;
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(free, [], AlternativeCost: way)));
        await game.ResolveAsync();
        Assert.Equal(15, game.Alice.LifeTotal);
    }

    // CR 119.7: the other half of each instruction still happens.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AfterSkullcrackNobodyGainsLifeAndTheRestHappens(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var foe = game.Players[^1];
        game.SetTurn(game.Alice, turn: 2);
        await ScenarioKit.Cast(game, foe, "Skullcrack", "1R", game.Alice);
        await game.ResolveAsync();
        Assert.Equal(17, game.Alice.LifeTotal);

        var food = Token(game, PredefinedToken.Food);
        var spare = Token(game, PredefinedToken.Food);
        var cat = game.Place(game.Alice, "Cauldron Familiar", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, food.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, food.Zone);
        Assert.Equal(17, game.Alice.LifeTotal);

        Assert.True(await game.ActivateAsync(game.Alice, cat.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, spare.Zone);
        Assert.Equal(ZoneType.Battlefield, cat.Zone);
        Assert.Equal(17, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(19, player.LifeTotal));

        var priest = game.Place(game.Alice, "Anointer Priest", ZoneType.Graveyard);
        game.AddMana(game.Alice, "3W");
        Assert.True(await game.ActivateAsync(game.Alice, priest.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.Equal(17, game.Alice.LifeTotal);
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true, Name: "Anointer Priest" });
        await game.RunTurnAsync(game.Alice, 2);
        game.SetTurn(game.Alice, turn: 3);
        Spirit(game, game.Alice);
        await game.ResolveAsync();
        Assert.Equal(18, game.Alice.LifeTotal);
    }

    // CR 702.128a, 603.6a: the token copy is a creature token that enters under your control, and it sees itself.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheEmbalmedPriestSeesItsOwnArrival(int seats, bool another)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        if (another) game.Place(game.Alice, "Anointer Priest");
        var priest = game.Place(game.Alice, "Anointer Priest", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3W");
        Assert.True(await game.ActivateAsync(game.Alice, priest.Abilities.OfType<ActivatedAbility>().Single()));
        Assert.Equal(ZoneType.Exile, priest.Zone);
        await game.ResolveAsync();
        Assert.Equal(another ? 22 : 21, game.Alice.LifeTotal);
    }

    // CR 602.2b, 701.21a: a creature given up for mana isn't given up for its own ability.
    [Theory]
    [InlineData("Phyrexian Altar", "{R}", 2)]
    [InlineData("Krark-Clan Ironworks", "{C}{C}", 4)]
    public async Task HopeGivenToAnAltarRestrictsNobody(string outlet, string cost, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var deck = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(deck);
        var foe = game.Players[^1];
        var hope = (Permanent)game.Place(game.Alice, "Hope of Ghirapur");
        var altar = game.Place(game.Alice, outlet);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(hope, foe)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(19, foe.LifeTotal);
        game.SetTurn(game.Alice, StepStateType.PostCombatMain, 2);
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);
        game.Script(game.Alice).QueueChoice(_ => [hope]);
        game.Script(game.Alice).QueueMana(request => PaymentAnswerFor(request, altar, hope));
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, hope.Zone);
        Assert.False(await game.ActivateAsync(game.Alice, hope.Abilities.OfType<ActivatedAbility>().Single(), foe));
        Assert.False(CastingRestrictions.CannotCastNoncreatureSpell(foe));
    }

    // CR 702.84a, 614.1a: exile, whatever takes it off the battlefield, an altar's price included.
    [Theory]
    [InlineData(2, "Phyrexian Altar")]
    [InlineData(4, "Ashnod's Altar")]
    [InlineData(4, "Phyrexian Tower")]
    public async Task AnUnearthedStingerGivenToAnAltarIsExiled(int seats, string outlet)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var altar = game.Place(game.Alice, outlet);
        var stinger = (Permanent)game.Place(game.Alice, "Vithian Stinger", ZoneType.Graveyard);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.ActivateAsync(game.Alice,
            stinger.Abilities.OfType<ActivatedAbility>().Single(a => a.ActivatedFrom == ZoneType.Graveyard)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, stinger.Zone);
        Assert.True(await game.ActivateAsync(game.Alice,
            stinger.Abilities.OfType<ActivatedAbility>().Single(a => a.ActivatedFrom != ZoneType.Graveyard), foe));
        var cost = outlet switch { "Ashnod's Altar" => "{C}{C}", "Phyrexian Tower" => "{B}{B}", _ => "{B}" };
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(19, foe.LifeTotal);
        game.Script(game.Alice).QueueChoice(_ => [stinger]);
        game.Script(game.Alice).QueueMana(request => PaymentAnswerFor(request, altar, stinger));
        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.Equal(ZoneType.Exile, stinger.Zone);
    }

    // CR 701.23, 305.2, 400.7. Both basics are built from definitions, and the returned elf keeps its infect.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConvertedLandsAndCreaturesComeBackWhole(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Wastes", "Swamp", "Mountain", "Forest"]), playersGame: true);
        var foe = game.Players[^1];
        game.SetTurn(game.Alice, turn: 2);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c.Name == "Wastes"));
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(c => c.Name == "Swamp"));
        await ScenarioKit.Cast(game, game.Alice, "Cultivate", "2G");
        await game.ResolveAsync();
        var wastes = (Permanent)Assert.Single(game.Alice.Zones.Battlefield.CardsView);
        Assert.Equal("Wastes", wastes.Name);
        Assert.True(wastes.IsTapped);
        var swamp = Assert.Single(game.Alice.Zones.Hand.CardsView);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(swamp)));
        var elf = (Permanent)game.Place(game.Alice, "Glistener Elf", ZoneType.Graveyard);
        var unearth = game.Place(game.Alice, "Unearth", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, unearth, elf));
        await game.ResolveAsync();
        Assert.True(((Permanent)swamp).IsTapped);
        Assert.Equal(ZoneType.Battlefield, elf.Zone);

        wastes.Untap();
        var colorless = game.Place(game.Alice, new Artifact("Payment fixture", "{C}"), ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, colorless));
        await game.ResolveAsync();
        Assert.True(wastes.IsTapped);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(elf, foe)]));
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Equal(1, foe.PoisonCounters);
        Assert.Equal(20, foe.LifeTotal);
    }

    // CR 106.6, 702.10b: the rider follows the Arena's mana, not the Drum's.
    [Theory]
    [InlineData("Hill Giant", "Springleaf Drum")]
    [InlineData("Hill Giant", "Survivors' Encampment")]
    [InlineData("Reckless Wurm", "Springleaf Drum")]
    public async Task ArenaManaGivesHasteBesideATappedCreaturesMana(string creature, string other)
    {
        foreach (var arena in new[] { false, true })
        {
            using var game = new TestGame(carol: new(), dave: new());
            var glory = (Permanent)game.Place(game.Alice, "Arena of Glory");
            var helper = (Permanent)game.Place(game.Alice, other);
            var token = Spirit(game, game.Alice);
            var card = game.Place(game.Alice, creature, ZoneType.Hand);
            game.SetTurn(game.Alice, turn: 2);
            if (arena)
            {
                game.AddMana(game.Alice, "R");
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(glory,
                    glory.Abilities.OfType<IManaAbility>().Single(a => a.ManaGenerated.TotalValue == 2))));
            }
            // The helper makes the last mana.
            game.AddMana(game.Alice, new string('R', (creature == "Hill Giant" ? 4 : 5) - 1 - (arena ? 2 : 0)));
            game.Script(game.Alice).QueueMana(request => PaymentAnswerFor(request, helper, token));
            Assert.True(await game.CastAsync(game.Alice, card));
            Assert.True(token.IsTapped);
            await game.ResolveAsync();
            Assert.Equal(arena, CombatHaste((Permanent)card));
        }
    }

    // CR 509.1b: each permission adds its own block; "any number" covers them all.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 6)]
    public async Task EveryBlockingPermissionCounts(bool aura, int capacity)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), carol: new(), dave: new());
        var foe = game.Bob;
        var attackers = Enumerable.Range(0, 6).Select(i =>
            (Permanent)game.Place(game.Alice, i == 0 ? "Glistener Elf" : "Memnite")).ToArray();
        var blocker = (Permanent)game.Place(foe, "Gigantosaurus");
        game.Place(foe, "Brave the Sands");
        game.Place(foe, "High Ground");
        if (aura)
        {
            game.SetTurn(foe);
            await ScenarioKit.Cast(game, foe, "Entangler", "2WW", blocker);
            await game.ResolveAsync();
        }
        var limit = foe.Game!.Services.Effects.BlockingCapacity(blocker);
        if (aura) Assert.Null(limit);
        else Assert.Equal(3L, limit);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, foe)).ToList()));
        game.Script(foe).QueueBlockers(new BlockPlan(attackers.Take(capacity).Select(a => new BlockerDeclaration(blocker, a)).ToList()));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20 - (6 - capacity), foe.LifeTotal);
        Assert.Equal(1, blocker.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(0, foe.PoisonCounters);
    }

    // The bots' own declarations with several permissions and infect on both sides: legal, and no silly trade.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotBlocksSeveralAttackersAndKeepsPoisonAway(bool client)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var foe = game.Bob;
        var attackers = new[] { "Glistener Elf", "Glistener Elf", "Memnite" }.Select(n => (Permanent)game.Place(game.Alice, n)).ToArray();
        var wurm = (Permanent)game.Place(foe, "Craw Wurm");
        game.Place(foe, "Phyrexian Crusader");
        game.Place(foe, "Brave the Sands");
        game.Place(foe, "High Ground");
        foe.AddPoisonCounters(8);
        game.SetAgent(foe, Bot(foe, client));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, foe)).ToList()));
        await game.RunTurnAsync(game.Alice);

        Assert.False(foe.HasLost);
        Assert.Equal(8, foe.PoisonCounters);
        output.WriteLine($"client {client}: life {foe.LifeTotal}, wurm {wurm.Zone} with {wurm.Counters.Count(CounterType.MinusOneMinusOne)}");
        Assert.Equal(ZoneType.Battlefield, wurm.Zone);
    }

    // CR 109.5, 119.7: a gain for a named player is worth stopping for whoever it reaches.
    [Theory]
    [InlineData("opponent aims at itself", true)]
    [InlineData("opponent aims at the bot", false)]
    [InlineData("each player, by an opponent", true)]
    [InlineData("each player, by the bot", true)]
    public async Task BothBotsStopTheGainOfThePlayerItNames(string how, bool stops)
    {
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
            {
                using var floor = TestGame.AtLeastSeats(seats);
                using var game = new TestGame();
                var foe = game.Players[^1];
                game.Place(game.Alice, "Roiling Vortex");
                game.Place(game.Alice, "Mountain");
                var actor = how.EndsWith("by the bot", StringComparison.Ordinal) ? game.Alice : foe;
                game.SetTurn(actor, turn: 2);
                if (how.StartsWith("each", StringComparison.Ordinal))
                {
                    await game.EnterAsync(actor, "Centaur Peacemaker");
                    game.Services.Triggers.PutPendingTriggersOnStack(actor);
                }
                else
                {
                    game.AddMana(actor, "GW");
                    Assert.True(await game.CastAsync(actor, game.Place(actor, "Heroes' Reunion", ZoneType.Hand),
                        how.EndsWith("the bot", StringComparison.Ordinal) ? game.Alice : foe));
                }
                Assert.False(game.Services.Stack.IsEmpty);

                var action = await Bot(game.Alice, client).ChoosePriorityActionAsync(game.Context(game.Alice));
                Assert.True(stops == action is PriorityAction.ActivateAbility, $"{how}, client {client}, {seats} seats: {action}");
                if (!stops) continue;
                Assert.True(await game.ActAsync(game.Alice, action));
                await game.ResolveAsync();
                Assert.Equal(how.StartsWith("each", StringComparison.Ordinal) ? 24 : 20, game.Alice.LifeTotal);
                Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
            }
    }

    // Decks with cards of every family above; half the seats play each bot.
    [Theory]
    [InlineData(805)]
    [InlineData(4242)]
    public async Task FourBotsPlayWithTheConvertedCards(int seed)
    {
        string[] lands = ["Island", "Swamp", "Mountain", "Forest", "Plains", "Swamp", "Forest", "Island"];
        TestSeat Deck(params string[] cards) => new(Life: 16, Deck: [.. lands, .. cards, .. lands]);
        using var game = new TestGame(
            Deck("Glistener Elf", "Thrummingbird", "Throne of Geth", "Tome Scour", "Unearth", "Mystical Tutor", "Evolution Sage"),
            Deck("Skullcrack", "Hope of Ghirapur", "Reckless Wurm", "The Underworld Cookbook", "Krark-Clan Ironworks", "Fabricate"),
            Deck("Phyrexian Crusader", "Vithian Stinger", "Phyrexian Altar", "Kolaghan's Command", "Cauldron Familiar", "Dark Withering"),
            seed, dave: Deck("Anointer Priest", "Brave the Sands", "High Ground", "Cultivate", "Springleaf Drum", "Jaspera Sentinel", "Worldly Tutor"),
            playersGame: true);
        string[] hands = ["Glistener Elf", "Hope of Ghirapur", "Phyrexian Crusader", "Anointer Priest"];
        for (var i = 0; i < 4; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == (seed & 1) ? Bot(player, client: true) : Bot(player, client: false));
            foreach (var land in new[] { "Island", "Swamp", "Mountain", "Forest", "Plains" }) game.Place(player, land);
            game.Place(player, hands[i], ZoneType.Hand);
            Token(game, PredefinedToken.Treasure, player);
        }
        game.Place(game.Alice, "Karn's Bastion");
        game.Place(game.Bob, "Roiling Vortex");
        var casts = game.Record<SpellCastEvent>();
        var actions = game.Record<KeywordActionEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 60).WaitAsync(HangGuard.Bound);

        output.WriteLine($"seed {seed}: {result.TurnsPlayed} turns, winner {result.Winner?.Name}, cast "
            + string.Join(", ", casts.Select(c => c.Spell.Card.Name).GroupBy(n => n).Select(g => $"{g.Key} x{g.Count()}"))
            + "; " + string.Join(", ", actions.GroupBy(a => a.Action).Select(g => $"{g.Key} x{g.Count()}")));
        foreach (var fault in faults.Faults) output.WriteLine(fault.ToString()!);
        Assert.Empty(faults.Faults);
        Assert.Equal(4, result.Standing.Rows.Count);
    }

    private static bool CombatHaste(Permanent permanent) => permanent.HasEffectiveKeyword("Haste");

    private static bool Foodful(ActivatedAbility ability) =>
        ability.Definition is ActivatedAbilityDef { Effect: EffectDef.CreatePredefinedTokens };

    private static int Foods(TestGame game) => game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Food Token");

    private static Majik.Core.Payments.PaymentAnswer PaymentAnswerFor(Majik.Core.Payments.PaymentRequest request, ICard source, ICard material)
    {
        var line = Enumerable.Range(0, source.Abilities.OfType<IManaAbility>().Count()).First(index =>
        {
            var use = Majik.Core.Payments.ManaAbilityUse.Of(source, index) with { CostObjects = [material] };
            return request.Check(Majik.Core.Payments.PaymentAnswer.Of(request.PlanWith([use]))) is null;
        });
        return Majik.Core.Payments.PaymentAnswer.Of(request.PlanWith(
            [Majik.Core.Payments.ManaAbilityUse.Of(source, line) with { CostObjects = [material] }]));
    }

    private static Permanent Token(TestGame game, PredefinedToken kind, Player? player = null)
    {
        using var scope = game.Game.EnterScope();
        TokenFactory.CreatePredefined(kind, player ?? game.Alice, 1, game.Services.Zones);
        return (Permanent)(player ?? game.Alice).Zones.Battlefield.CardsView[^1];
    }

    private static Creature Spirit(TestGame game, Player player)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [Majik.Core.Cards.Types.CardSubtype.Spirit]), player, game.Services.Zones);
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 31, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
