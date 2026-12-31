using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedKeywordActionGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task CourageInCrisisProliferatesTheCounterItJustPlaced(int seats, bool targetLeaves)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var actions = game.Record<KeywordActionEvent>();
        var spell = InHand(game, "Courage in Crisis");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GGG");
        var reversed = game.Record<CastReversedEvent>();
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", reversed.Select(evt => evt.Reason)));

        if (targetLeaves)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Exile);
        }
        else
        {
            game.Script(game.Alice).QueueChoice(options =>
            {
                Assert.Contains(target, options);
                return [target];
            });
        }

        await game.ResolveAsync();
        Assert.Equal(targetLeaves ? 0 : 2, target.Counters.Count(CounterType.PlusOnePlusOne));
        if (targetLeaves) Assert.Empty(actions);
        else Assert.Equal(KeywordActionFamilies.Proliferate, Assert.Single(actions).Action);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, false, true)]
    public async Task DeadlyVisitFinishesBeforeTheSurveilWatcherResolves(int seats, bool targetLeaves, bool emptyLibrary)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var target = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var watcher = (Permanent)game.Place(you, DefinitionBuild.Build(Definition("Dimir Spybug"), you));
        var spell = game.Place(you, "Deadly Visit", ZoneType.Hand);
        ICard? kept = null;
        ICard? moved = null;
        if (!emptyLibrary)
        {
            kept = game.Place(you, "Island", ZoneType.Library);
            moved = game.Place(you, "Swamp", ZoneType.Library);
            if (!targetLeaves)
                game.Script(you).QueueSurveilDecision(new SurveilAction.SurveilDecision([moved], [kept]));
        }
        var duringSurveil = new List<(ZoneType Target, int Counters)>();
        game.Services.EventBus.Subscribe<SurveilEvent>(_ => duringSurveil.Add((target.Zone,
            watcher.Counters.Count(CounterType.PlusOnePlusOne))));
        game.SetTurn(you);
        game.AddMana(you, "BBBBB");
        Assert.True(await game.CastAsync(you, spell, target));
        if (targetLeaves) game.Leave(target, ZoneType.Exile);

        await game.ResolveAsync();

        if (targetLeaves)
        {
            Assert.Empty(duringSurveil);
            Assert.Equal(0, watcher.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(ZoneType.Library, moved!.Zone);
        }
        else
        {
            Assert.Equal((ZoneType.Graveyard, 0), Assert.Single(duringSurveil));
            Assert.Equal(1, watcher.Counters.Count(CounterType.PlusOnePlusOne));
            if (moved is not null)
            {
                Assert.Equal(ZoneType.Graveyard, moved.Zone);
                Assert.Same(kept, Assert.Single(you.Zones.Library.CardsView));
            }
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ConfirmSuspicionsInvestigatesThreeTimesAfterCountering(int seats, bool doubleTokens)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        if (doubleTokens) game.Place(you, "Parallel Lives");
        game.SetTurn(opponent);
        var bear = game.Place(opponent, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(opponent, "GG");
        Assert.True(await game.CastAsync(opponent, bear));

        var counter = Assert.Single(game.Services.Stack.GetAll());
        var investigations = new List<(KeywordActionEvent Action, ZoneType TargetZone)>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(evt =>
        {
            if (evt.Action == KeywordActionFamilies.Investigate) investigations.Add((evt, bear.Zone));
        });
        game.AddMana(you, "UUUUU");
        Assert.True(await game.CastAsync(you, InHand(game, "Confirm Suspicions"), counter));
        await game.ResolveAsync();

        Assert.Equal(3, investigations.Count);
        Assert.All(investigations, item =>
        {
            Assert.Equal(ZoneType.Graveyard, item.TargetZone);
            Assert.Same(you, item.Action.Player);
            Assert.Equal(doubleTokens ? 2 : 1, item.Action.Objects.Count);
        });
        var clues = investigations.SelectMany(result => result.Action.Objects).ToArray();
        Assert.Equal(clues.Length, clues.Distinct().Count());
        Assert.All(clues, clue => Assert.True(clue.Zone == ZoneType.Battlefield && clue.Name == "Clue Token"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RoaleskLetsYouChooseDifferentRecipientsForBothProliferations(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Players[^1];
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        creature.Counters.Add(CounterType.PlusOnePlusOne, 1);
        foe.AddPoisonCounters(1);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(Definition("Roalesk, Apex Hybrid"), you));
        var actions = game.Record<KeywordActionEvent>();
        game.Script(you).QueueChoice(choices => [Assert.Single(choices, pick => ReferenceEquals(creature, pick))]);
        game.Script(you).QueueChoice(choices => [Assert.Single(choices, pick => ReferenceEquals(foe, pick))]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(2, actions.Count(action => action.Action == KeywordActionFamilies.Proliferate && action.Player == you));
        Assert.Equal(2, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, foe.PoisonCounters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CaveDiverAndWalkerSeeOneExploreByYourCreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var watcher = (Permanent)game.Place(you, DefinitionBuild.Build(Definition("Merfolk Cave-Diver"), you));
        var walker = (Permanent)game.Place(you, DefinitionBuild.Build(Definition("Wildgrowth Walker"), you));
        var startingLife = you.LifeTotal;
        var startingPower = watcher.GetEffectivePower();
        game.Enter(opponent, "Cenote Scout");
        await game.ResolveAsync();
        Assert.Equal(startingPower, watcher.GetEffectivePower());
        Assert.Equal(startingLife, you.LifeTotal);
        Assert.Equal(0, walker.Counters.Count(CounterType.PlusOnePlusOne));

        // With nothing to reveal, the creature still explores (CR 701.44b–c).
        var actions = game.Record<KeywordActionEvent>();
        var scout = game.Enter(you, "Cenote Scout");
        await game.ResolveAsync();

        Assert.Equal(startingPower + 1, watcher.GetEffectivePower());
        Assert.Equal(startingLife + 3, you.LifeTotal);
        Assert.Equal(1, walker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(scout, Assert.Single(Assert.Single(actions, evt => evt.Action == KeywordActionFamilies.Explore).Objects));
    }

    [Theory]
    [InlineData(2, -1)]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 0)]
    public async Task SoothsayerSurveilsAfterEitherLifeChange(int seats, int life)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, DefinitionBuild.Build(Definition("Starlit Soothsayer"), you));
        if (life > 0) you.GainLife(life);
        if (life < 0) you.LoseLife(-life);
        if (life == 0) game.Players[^1].LoseLife(1);
        var actions = game.Record<SurveilEvent>();

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        Assert.Equal(life == 0 ? 0 : 1, actions.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task GambitDrawsBeforeProliferatingEvenWithOneCardLeft(int seats, bool shortLibrary)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(you);
        game.AddMana(you, "UUUU");
        game.Place(you, "Island", ZoneType.Library);
        if (!shortLibrary) game.Place(you, "Forest", ZoneType.Library);
        foe.AddPoisonCounters(1);
        var handAtProliferation = new List<int>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(evt =>
        {
            if (evt.Action == KeywordActionFamilies.Proliferate) handAtProliferation.Add(you.Zones.Hand.Count);
        });
        game.Script(you).QueueChoice(picks => [Assert.Single(picks, pick => ReferenceEquals(foe, pick))]);
        Assert.True(await game.CastAsync(you, InHand(game, "Tezzeret's Gambit")));
        await game.ResolveAsync();

        Assert.Equal(shortLibrary ? 1 : 2, Assert.Single(handAtProliferation));
        Assert.Equal(2, foe.PoisonCounters);
        Assert.Equal(shortLibrary, you.HasLost);
    }

    [Theory]
    [InlineData("Courage in Crisis", 17, true)]
    [InlineData("Drown in Ichor", 41, false)]
    public async Task EitherBotFinishesAFourSeatGameAfterProliferating(string name, int seed, bool client)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 16).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == client
                ? BotSeat.Create(player, "Default", seed + i, "heuristic")
                : new HeuristicBotAgent());
        }

        game.Place(you, "Grizzly Bears");
        game.Place(foe, "Grizzly Bears");
        foreach (var land in new[] { "Forest", "Forest", "Forest", "Swamp", "Swamp" }) game.Place(you, land);
        foe.AddPoisonCounters(1);
        var spell = game.Place(you, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var reversals = game.Record<CastReversedEvent>();
        var actions = game.Record<KeywordActionEvent>();

        var result = await game.PlayOnAsync(you, turn: 1, lastTurn: 75).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.NotNull(result.Winner);
        Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, spell));
        Assert.Empty(reversals);
        var action = Assert.Single(actions, evt => evt.Action == KeywordActionFamilies.Proliferate);
        Assert.Same(you, action.Player);
        Assert.Equal(2, foe.PoisonCounters);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 12)]
    [InlineData(true, 12)]
    public async Task EitherBotAccountsForNotionRainsDamageBeforeCasting(bool client, int life)
    {
        using var game = new TestGame(seed: 113, carol: new(), dave: new());
        var you = game.Alice;
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 113, "heuristic") : new HeuristicBotAgent();
        for (var i = 0; i < 8; i++) game.Place(you, "Forest", ZoneType.Library);
        var spell = game.Place(you, "Notion Rain", ZoneType.Hand);
        you.LifeTotal = life;
        game.SetTurn(you);
        game.AddMana(you, "1UB");

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));

        if (life == 2) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotOnlyCastsSelfCostSpellsAtSurvivableLife(bool client)
    {
        (string Name, int Cost)[] cards =
        [
            ("Ambition's Cost", 3), ("Ancient Craving", 3), ("Cruel Truths", 2), ("Demon's Due", 2),
            ("Diresight", 2), ("Night's Whisper", 2), ("Notion Rain", 2), ("Read the Bones", 2),
            ("Risky Research", 2), ("Succumb to Temptation", 2), ("Visions of Villainy", 2),
        ];
        foreach (var (name, cost) in cards)
        {
            for (var life = 1; life <= 3; life++)
            {
                using var game = new TestGame(seed: 113, carol: new(), dave: new());
                var you = game.Alice;
                IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 113, "heuristic") : new HeuristicBotAgent();
                for (var i = 0; i < 8; i++) game.Place(you, "Forest", ZoneType.Library);
                var spell = game.Place(you, name, ZoneType.Hand);
                you.LifeTotal = life;
                game.SetTurn(you);
                game.AddMana(you, "4BBUU");

                var action = await bot.ChoosePriorityActionAsync(game.Context(you));

                var casts = action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell);
                Assert.True(casts == (life > cost), $"{name} at {life}: {action}");
            }
        }
    }

    private static ICard InHand(TestGame game, string name) =>
        game.Place(game.Alice, DefinitionBuild.Build(Definition(name), game.Alice), ZoneType.Hand);

    private static CardDefinition Definition(string name)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return result.Card.Definition;
    }
}
