using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays the printed cards through the facade")]
public sealed class OwnSourceInAGameTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    [InlineData(4, 100)]
    public async Task TimidDrakeTriggersForEachSimultaneousEntrantAndMovesOnce(int seats, int count)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Timid Drake");
        var entrants = Enumerable.Range(0, count).Select(i => i % 2 == 0
            ? game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand)
            : game.Place(game.Alice, "Wind Drake", ZoneType.Hand)).ToArray();
        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            foreach (var entrant in entrants)
                game.Services.Zones.MoveCard(entrant, ZoneType.Hand, ZoneType.Battlefield, entrant.Owner);
        }

        Assert.Equal(count, game.Services.Triggers.PendingCount);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(count == 0 ? ZoneType.Battlefield : ZoneType.Hand, source.Zone);
        Assert.Equal(count == 0 ? 0 : 1, moves.Count(move => move.Card == source && move.ToZone == ZoneType.Hand));
        Assert.All(entrants, entrant => Assert.Equal(ZoneType.Battlefield, entrant.Zone));
    }

    // CR 707.10 and 702.26b: copies keep the original source, even in a fork where it phases out.
    [Fact]
    public async Task ADrakesCopiedTriggerKeepsTheOriginalSourceInEachFork()
    {
        using var game = new TestGame(carol: new());
        var drake = game.Place(game.Alice, "Timid Drake");
        game.Enter(game.Bob, "Grizzly Bears");
        var stack = game.Services.Stack;
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var original = Assert.IsType<StackEntry>(Assert.Single(stack.TargetableEntries()));
        var copy = OntoTheStack.CopyTriggeredMode(stack, original, game.Carol, game.Services.EventBus);
        Assert.Equal(drake.Ref, copy.SourceObject);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);

        var owner = fork.State.PlayerFor(game.Alice);
        var forkedDrake = Assert.IsAssignableFrom<Permanent>(Assert.Single(owner.Zones.Battlefield.CardsView));
        using (fork.Driver.Open())
        {
            forkedDrake.SetPhasedStatus(new(owner.Id));
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Empty(fork.Game.Services.Stack.TargetableEntries());
        Assert.True(forkedDrake.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, forkedDrake.Zone);
        Assert.Equal(ZoneType.Battlefield, drake.Zone);

        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Single(moves, move => move.Card == drake && move.ToZone == ZoneType.Hand);
        Assert.Contains(drake, game.Alice.Zones.Hand.CardsView);
        Assert.DoesNotContain(drake, game.Carol.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TigerSealTapsOnlyItselfInItsControllersUpkeep(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Tiger-Seal");
        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.False(source.IsTapped);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.True(source.IsTapped);
        Assert.False(bystander.IsTapped);
    }

    [Fact]
    public async Task TigerSealsSecondDrawUntapsItBeforeThePendingUpkeepTapResolves()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]));
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Tiger-Seal");
        game.SetTurn(you);
        source.Tap();
        var changes = new List<string>();
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e => { if (e.Permanent == source) changes.Add("untap"); });
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e => { if (e.Permanent == source) changes.Add("tap"); });
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var pending = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Same(source, pending.Source);
            game.PushSpell(you, game.Game.CreateCard(you, "Think Twice"),
                new Effect("Draw twice", async context => await Fx.DrawCardsAsync(you, 2, context)));
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(new[] { "untap", "tap" }, changes);
        Assert.True(source.IsTapped);
    }

    // CR 201.5, 603.4: the condition names the source and the event supplies a distinct entrant.
    [Theory]
    [InlineData("has no charge counters", "tap it", false)]
    [InlineData("has fewer than three charge counters", "tap it", false)]
    [InlineData("has no charge counters", "return it to its owner's hand", true)]
    public async Task ItNamesTheSourceInTheConditionInsteadOfTheEntrant(string condition, string words, bool returns)
    {
        var when = $"Whenever another creature you control enters, if this creature {condition} on it";
        var frame = TriggerProductGame.Frame(when, words);
        var (source, entrant) = await Play(frame);
        Check(source, entrant);

        var wrong = returns ? (EffectDef)new EffectDef.ReturnToOwnersHand(new Affected.TriggeringPermanent())
            : new EffectDef.Tap(new Affected.TriggeringPermanent());
        var (wrongSource, wrongEntrant) = await Play(frame with { Effect = wrong });
        Assert.Equal(returns ? ZoneType.Hand : ZoneType.Battlefield, wrongEntrant.Zone);
        if (!returns) Assert.True(wrongEntrant.IsTapped);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Check(wrongSource, wrongEntrant));

        void Check(Permanent original, Permanent other)
        {
            Assert.Equal(returns ? ZoneType.Hand : ZoneType.Battlefield, original.Zone);
            Assert.Equal(!returns, original.IsTapped);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
            Assert.False(other.IsTapped);
        }

        static async Task<(Permanent Source, Permanent Entrant)> Play(TriggeredAbilityDef ability)
        {
            using var game = new TestGame();
            var source = (Permanent)game.Place(game.Alice,
                DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 2, 2).WithAbility(ability).Build(), game.Alice));
            var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
            await game.ResolveAsync();
            return (source, entrant);
        }
    }

    [Fact]
    public async Task ATokenCopyOfTigerSealTapsOnItsOwnControllersUpkeep()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, "Tiger-Seal");
        var copy = await BuildContextAurasInAGameTests.CopyToken(game, original);

        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(copy.IsTapped);
        Assert.False(original.IsTapped);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ACartoucheCanLeaveButTheTrialsOriginalObjectMustStillBePresent(bool blink, bool phaseOut)
    {
        using var game = new TestGame(carol: new());
        var controller = game.Carol!;
        var trial = (Permanent)game.Place(game.Alice, "Trial of Strength");
        trial.ChangeController(controller);
        var cartouche = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Cartouche", "{W}")
            .WithSubtype(CardSubtype.Cartouche).Build(), controller);
        game.Enter(controller, cartouche);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        Assert.Equal(trial.Ref, firing.SourceObject);
        Assert.Same(controller, firing.Controller);
        Assert.Empty(firing.TargetRequests);
        game.Leave(cartouche, ZoneType.Exile);
        if (blink)
        {
            game.Leave(trial, ZoneType.Exile);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(trial, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(firing.SourceObject, trial.Ref);
        }
        if (phaseOut)
        {
            trial.SetPhasedStatus(new(controller.Id));
            Assert.Equal(firing.SourceObject, trial.Ref);
        }

        await game.ResolveAsync();
        var returned = !blink && !phaseOut;
        Assert.Equal(returned ? ZoneType.Hand : ZoneType.Battlefield, trial.Zone);
        Assert.Equal(returned, game.Alice.Zones.Hand.CardsView.Contains(trial));
        Assert.DoesNotContain(trial, controller.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACounterPlacedAfterTheEndStepTriggerKeepsTheChargerInPlay(bool putCounter)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Shatterskull Charger");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.Equal(1, game.Services.Stack.Count);
            if (putCounter) source.Counters.Add(CounterType.PlusOnePlusOne);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(putCounter ? ZoneType.Battlefield : ZoneType.Hand, source.Zone);
    }

    [Theory]
    [InlineData(6, false, false)]
    [InlineData(7, true, false)]
    [InlineData(7, false, true)]
    public async Task TheAutomatonCountsEveryPermanentAtBothChecks(int total, bool leavesInResponse, bool returns)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Complex Automaton");
        for (var i = 1; i < total - 1; i++) game.Place(game.Alice, "Island");
        var enchantment = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Equal(total == 7 ? 1 : 0, game.Services.Stack.Count);
            if (leavesInResponse) game.Leave(enchantment, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(returns ? ZoneType.Hand : ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DreamTrawlerGainsHexproofWhetherOrNotItWasAlreadyTapped(bool tapped)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Dream Trawler");
        var discarded = game.Place(game.Alice, "Island", ZoneType.Hand);
        if (tapped) source.Tap();
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        Assert.True(source.HasEffectiveKeyword("Hexproof"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.False(source.HasEffectiveKeyword("Hexproof"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepTheirCardUntilHexproofSavesTheTappedTrawler(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: 363254700);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Dream Trawler");
        source.Tap();
        var first = game.Place(you, "Island", ZoneType.Hand);
        var spare = game.Place(you, "Island", ZoneType.Hand);
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 363254700, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(game.Bob);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var murder = game.Place(game.Bob, "Murder", ZoneType.Hand);
        game.AddMana(game.Bob, "1BB");
        game.Script(game.Bob).QueueTargets([source]);
        Assert.True(await game.CastAsync(game.Bob, murder));
        var save = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(source, save.Ability.Source);
        Assert.True(await game.ActAsync(you, save));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();

        Assert.True(source.HasEffectiveKeyword("Hexproof"));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Single(new[] { first, spare }, card => card.Zone == ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Cavern Harpy", "", 2)]
    [InlineData("Foul Familiar", "B", 4)]
    public async Task AStolenSourcePaysLifeFromItsControllerAndReturnsToItsOwner(string name, string mana, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ChangeController(game.Bob);
        var before = game.Bob.LifeTotal;
        if (mana.Length > 0) game.AddMana(game.Bob, mana);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Bob, ability));
        Assert.Equal(before - 1, game.Bob.LifeTotal);
        OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
            game.Bob, game.Services.EventBus);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Single(moves, move => move.Card == source && move.ToZone == ZoneType.Hand);
        Assert.Contains(source, game.Alice.Zones.Hand.CardsView);
        Assert.DoesNotContain(source, game.Bob.Zones.Hand.CardsView);
        Assert.Equal(before - 1, game.Bob.LifeTotal);
    }

    // CR 800.4a: the departing player's objects and abilities leave with them.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task AStolenHarpysReturnDependsOnWhoLeavesTheGame(int departingSeat, bool returns)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Cavern Harpy");
        source.ChangeController(game.Bob);
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));

        var leaver = game.Players[departingSeat];
        leaver.LoseLife(leaver.LifeTotal);
        game.CheckStateBasedActions();
        Assert.True(leaver.HasLost);

        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(returns ? 1 : 0, moves.Count(move => move.Card == source && move.ToZone == ZoneType.Hand));
        Assert.Equal(returns, game.Alice.Zones.Hand.CardsView.Contains(source));
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(0, false, false)]
    [InlineData(20, true, false)]
    public async Task ExactLifeCanBePaidUnlessLifeLossIsForbidden(int life, bool prohibited, bool canPay)
    {
        using var game = new TestGame(alice: new TestSeat(Life: life == 0 ? 20 : life));
        var you = game.Alice;
        if (life == 0) you.LoseLife(20);
        if (prohibited)
            game.Services.Replacements.Register<LifeLossIntent>(new LambdaReplacement<LifeLossIntent>(
                (loss, _) => loss.Target == you, (_, _) => null, prohibition: true));
        var source = game.Place(you, "Cavern Harpy");
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());

        Assert.Equal(canPay, await game.ActivateAsync(you, ability));
        // CR 119.4, 704.5a: the payment is legal even if state-based actions will make its controller lose.
        Assert.Equal(life - (canPay ? 1 : 0), you.LifeTotal);
        if (!canPay) Assert.Equal(0, game.Services.Stack.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BenthicoreGainsShroudEvenWhenAStunCounterReplacesItsUntap(bool stunned)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Benthicore");
        var first = (Permanent)game.Place(game.Alice, "Woodland Changeling");
        var second = (Permanent)game.Place(game.Alice, "Woodland Changeling");
        source.Tap();
        if (stunned) source.Counters.Add(CounterType.Stun);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        await game.ResolveAsync();
        Assert.True(source.HasEffectiveKeyword("Shroud"));
        Assert.Equal(stunned, source.IsTapped);
        Assert.Equal(0, source.Counters.Count(CounterType.Stun));
    }

    [Fact]
    public async Task SteedWatchesASimultaneousDeathButItsFiringCannotTapTheNewSteed()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Fleshmad Steed");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await game.Services.Zones.MoveCardsToAsync([new(source, ZoneType.Graveyard), new(other, ZoneType.Graveyard)],
            new ResolutionContext(game.Alice, null, game.Context(game.Alice), []));
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(firing.SourceObject, source.Ref);
        await game.ResolveAsync();
        Assert.False(source.IsTapped);
    }

    [Fact]
    public async Task ASpellCannotMakeAnAlreadyTappedOgreBecomeTappedAgain()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Ogre Recluse");
        source.Tap();
        var taps = game.Record<PermanentTappedEvent>();
        var spell = game.Place(game.Bob, "Ornithopter", ZoneType.Hand);
        game.SetTurn(game.Bob);
        Assert.True(await game.CastAsync(game.Bob, spell));
        Assert.Equal(2, game.Services.Triggers.PendingCount + game.Services.Stack.Count);
        await game.ResolveAsync();
        Assert.Empty(taps);
        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CactuarStaysThroughItsFirstTurnAndReturnsOnTheNextOwnEndStep(int seats, bool entersDuringEndStep)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        game.SetTurn(game.Alice);
        if (entersDuringEndStep) await game.BeginStepAsync(StepStateType.End);
        var source = game.Enter(game.Alice, "Cactuar");
        if (!entersDuringEndStep) await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        foreach (var opponent in game.Players.Skip(1))
        {
            await game.RunTurnAsync(opponent);
            Assert.Equal(ZoneType.Battlefield, source.Zone);
        }
        await game.RunTurnAsync(game.Alice);
        Assert.Contains(source, game.Alice.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task BothBotsPlayTheEntryAndEndStepCardsInAFourSeatGame()
    {
        const int seed = 363254700;
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var who = game.Players[i];
            game.SetAgent(who, i % 2 == 0
                ? new BotPlayerAgent(who, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            for (var land = 0; land < 4; land++) game.Place(who, i == 1 ? "Island" : "Forest");
        }
        var cactuar = game.Place(game.Alice, "Cactuar", ZoneType.Hand);
        var drake = game.Place(game.Bob, "Timid Drake", ZoneType.Hand);
        var trial = game.Place(game.Carol!, "Trial of Strength", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 44).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.All(new[] { cactuar, drake, trial }, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
    }
}
