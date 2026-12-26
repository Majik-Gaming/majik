using FluentAssertions;
using Majik.Core.Primitives;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UndyingLinesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void NewlyCompletedCardsPassTheirDeckGate(int seats)
    {
        string[] cards = ["Butcher Ghoul", "Hound of Griselbrand", "Howlgeist", "Nearheath Stalker", "Pyreheart Wolf",
            "Sightless Ghoul", "Stormbound Geist", "Strangleroot Geist", "Vengeful Vampire", "Vorapede"];
        Family.PlayedCards().Should().Contain(cards);
        CardPlayability.RefusedIn(cards, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    // CR 704.8, 603.10a, 702.93a: undying sees the counters before either SBA.
    [Theory]
    [InlineData(2, "Butcher Ghoul", 2)]
    [InlineData(4, "Butcher Ghoul", 2)]
    [InlineData(2, "Young Wolf", 1)]
    [InlineData(4, "Young Wolf", 1)]
    [InlineData(2, "Strangleroot Geist", 1)]
    [InlineData(4, "Strangleroot Geist", 1)]
    public async Task SameStateBasedPassUsesCountersBeforeCancellation(int seats, string card, int plus)
    {
        CardPlayability.RefusedIn([card], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: seat, dave: seat);
        game.SetTurn(game.Bob);
        var bearer = (Permanent)game.Place(game.Alice, card);
        var original = bearer.Ref;
        CountersService.Add(bearer, CounterType.PlusOnePlusOne, plus);
        CountersService.Add(bearer, CounterType.MinusOneMinusOne, 3);
        var entries = WatchReturns(game);

        AtPriority(game, () => Firings(game).Should().BeEmpty());
        await game.ResolveAsync();

        entries.Should().BeEmpty();
        bearer.Zone.Should().Be(ZoneType.Graveyard);
        bearer.Ref.Should().NotBe(original);
        var old = game.Game.LastKnown(original)!.Status!.Counters;
        old.Count(CounterType.PlusOnePlusOne).Should().Be(plus);
        old.Count(CounterType.MinusOneMinusOne).Should().Be(3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SurvivorCancelsPairsAndUnblockedUndyingReturnsOnce(int seats)
    {
        var seat = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: seat, dave: seat);
        game.SetTurn(game.Bob);
        var survivor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CountersService.Add(survivor, CounterType.PlusOnePlusOne, 2);
        CountersService.Add(survivor, CounterType.MinusOneMinusOne);
        var dying = (Permanent)game.Place(game.Alice, "Young Wolf");
        var original = dying.Ref;
        Fx.DealDamage(dying, 1);
        var entries = WatchReturns(game);

        await game.ResolveAsync();

        survivor.Zone.Should().Be(ZoneType.Battlefield);
        survivor.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        survivor.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        entries.Should().Equal((dying, 1));
        dying.Zone.Should().Be(ZoneType.Battlefield);
        dying.Ref.Should().NotBe(original);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task APNAPUsesTheControllerAtDeathButTheReturnUsesTheOwner(int leavingSeat)
    {
        using var game = new TestGame(carol: new TestSeat());
        var stolen = (Permanent)game.Place(game.Alice, Ghoul);
        stolen.ChangeController(game.Bob);
        var other = (Permanent)game.Place(game.Carol, "Nearheath Stalker");
        var entries = WatchReturns(game);

        await KillTogether(game, [stolen, other]);
        await StackPending(game);
        Firings(game).Select(firing => (firing.Source, firing.Controller))
            .Should().Equal((stolen, game.Bob), (other, game.Carol));

        if (leavingSeat >= 0) _ = game.Game.ConcedeWhenNextChecked(game.Players[leavingSeat]);
        await game.ResolveAsync();

        if (leavingSeat >= 0)
        {
            entries.Should().Equal((other, 1));
            game.Players[leavingSeat].HasLost.Should().BeTrue();
            if (leavingSeat == 0) game.Alice.Zones.Graveyard.CardsView.Should().NotContain(stolen);
            else stolen.Zone.Should().Be(ZoneType.Graveyard);
        }
        else
        {
            entries.Should().Equal((other, 1), (stolen, 1));
            stolen.Controller.Should().Be(game.Alice);
        }
    }

    [Theory]
    [InlineData("loss")]
    [InlineData("Rest in Peace")]
    [InlineData("new graveyard object")]
    [InlineData("blink before death")]
    public async Task ReturnsOnlyTheObjectThatDiedWithItsAbility(string change)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        var entries = WatchReturns(game);
        if (change == "loss") game.Services.Effects.Register(AbilityEffects.LoseAll(bearer));
        if (change == "Rest in Peace")
        {
            await game.EnterAsync(game.Bob, change);
            await game.ResolveAsync();
        }
        if (change == "blink before death")
        {
            var before = bearer.Ref;
            game.Leave(bearer, ZoneType.Exile);
            game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            bearer.Ref.Should().NotBe(before);
        }

        game.Leave(bearer, ZoneType.Graveyard);
        AtPriority(game, () =>
        {
            Firings(game).Should().HaveCount(change is "loss" or "Rest in Peace" ? 0 : 1);
            if (change != "new graveyard object") return;
            game.Services.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
            game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Graveyard, game.Alice);
        });
        await game.ResolveAsync();

        entries.Should().HaveCount(change == "blink before death" ? 1 : 0);
        bearer.Zone.Should().Be(change switch
        {
            "Rest in Peace" => ZoneType.Exile,
            "blink before death" => ZoneType.Battlefield,
            _ => ZoneType.Graveyard,
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopiedCreatureReturnsWithItsOwnFaceAndCopiedTokenCannotReturn(bool token)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Ghoul);
        Permanent copy;
        if (token)
        {
            await ScenarioKit.Cast(game, game.Alice, "Rite of Replication", "2UU", original);
            await game.ResolveAsync();
            copy = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.IsToken);
        }
        else
        {
            game.Script(game.Alice).QueueFromPile(original);
            copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        }
        game.Services.Effects.Compute(copy).Name.Should().Be(Ghoul);
        var entries = WatchReturns(game);

        game.Leave(copy, ZoneType.Graveyard);
        AtPriority(game, () => Firings(game).Should().ContainSingle());
        // Choose no copy for Clone's second entry.
        if (!token) game.Script(game.Alice).QueueFromPile((ICard?)null);
        await game.ResolveAsync();

        entries.Should().HaveCount(token ? 0 : 1);
        if (!token)
        {
            entries.Should().Equal((copy, 1));
            game.Services.Effects.Compute(copy).Name.Should().Be("Clone");
        }
        original.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentTimedGrantsEachTriggerUntilTheyExpire(bool expired)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        EffectDef.GrantKeywords.GrantTo(bearer, Keyword);
        EffectDef.GrantKeywords.GrantTo(bearer, Keyword);
        if (expired) game.Services.Effects.ExpireEndOfTurn();
        var entries = WatchReturns(game);

        game.Leave(bearer, ZoneType.Graveyard);
        AtPriority(game, () => Firings(game).Should().HaveCount(expired ? 0 : 2));
        await game.ResolveAsync();

        entries.Should().HaveCount(expired ? 0 : 1);
    }

    [Theory]
    [InlineData("Hardened Scales", 2)]
    [InlineData("Solemnity", 0)]
    [InlineData("Containment Priest", -1)]
    public async Task ReturnUsesEntryReplacementsOnce(string replacement, int counters)
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        await game.EnterAsync(game.Alice, replacement);
        var entries = WatchReturns(game);
        var placements = game.Record<CounterAddedEvent>();

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (counters < 0) entries.Should().BeEmpty();
        else entries.Should().Equal((bearer, counters));
        bearer.Zone.Should().Be(counters < 0 ? ZoneType.Exile : ZoneType.Battlefield);
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(Math.Max(0, counters));
        placements.Where(e => e.Target == bearer).Should().HaveCount(counters > 0 ? 1 : 0);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 3)]
    public async Task ReturningOwnerOrdersTheCounterReplacements(int first, int expected)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Hardened Scales");
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        var entries = WatchReturns(game);
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == bearer && intent.IsEntering,
            (_, _) => throw new InvalidOperationException("This replacement asks the owner."),
            async (intent, _, context) =>
            {
                var doubleCounters = await context.Decisions.MayAsync(game.Alice, context.Game, "Double the counters?",
                    BotIntent.Buff, null, context.Ct);
                return doubleCounters ? intent with { Amount = intent.Amount * 2 } : intent;
            }, oneShot: true, tag: "Double the counters"));
        game.Script(game.Alice).QueueReplacementOrder(first);
        game.Script(game.Alice).QueueYesNo(true);

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        entries.Should().Equal((bearer, expected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersistChecksForTheOppositeCounter(bool minus)
    {
        using var game = new TestGame();
        var finks = (Permanent)game.Place(game.Alice, "Kitchen Finks");
        CountersService.Add(finks, minus ? CounterType.MinusOneMinusOne : CounterType.PlusOnePlusOne);
        game.Leave(finks, ZoneType.Graveyard);
        await game.ResolveAsync();

        finks.Zone.Should().Be(minus ? ZoneType.Graveyard : ZoneType.Battlefield);
        finks.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(minus ? 0 : 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    public async Task SimultaneousDeathsReturnEachEligibleObjectExactlyOnce(int count)
    {
        using var game = new TestGame();
        var bearers = Enumerable.Range(0, count).Select(i => (Permanent)game.Place(i % 2 == 0 ? game.Alice : game.Bob, Ghoul)).ToArray();
        var entries = WatchReturns(game);

        await KillTogether(game, bearers);
        AtPriority(game, () => Firings(game).Should().HaveCount(count));
        await game.ResolveAsync();

        entries.Select(entry => entry.Card).Should().BeEquivalentTo(bearers);
        entries.Should().OnlyContain(entry => entry.Counters == 1);
    }

    [Fact]
    public async Task ForkCarriesTheDeathHistoryAndKeepsItsGraveyardResponseLocal()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        var dying = bearer.Ref;
        game.Leave(bearer, ZoneType.Graveyard);
        await StackPending(game);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var forkBearer = (Permanent)fork.State.CopyOf(bearer);
        var firing = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        firing.SourceObject.Should().Be(dying);
        var original = Firings(game).Single();
        (firing.Id, firing.Timestamp).Should().Be((original.Id, original.Timestamp));
        firing.SourceView(forkBearer).Status.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        using (fork.Driver.Open())
        {
            var zones = fork.Game.Services.Zones;
            zones.MoveCard(forkBearer, ZoneType.Graveyard, ZoneType.Exile, forkBearer.Owner);
            zones.MoveCard(forkBearer, ZoneType.Exile, ZoneType.Graveyard, forkBearer.Owner);
            await fork.Driver.PriorityRoundAsync();
        }
        forkBearer.Zone.Should().Be(ZoneType.Graveyard);
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true)
            .Should().Be(before);
        await game.ResolveAsync();
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    /// <summary>CR 603.3a, 702.93a: a copy taken while the trigger waits or is on the stack returns the card to its owner.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ForkReturnsTheCardToItsOwnerFromAWaitingOrStackedTrigger(bool stacked, bool stolen)
    {
        using var game = new TestGame(carol: new TestSeat());
        var bearer = (Permanent)game.Place(game.Alice, Ghoul);
        if (stolen) bearer.ChangeController(game.Bob);
        game.SetTurn(game.Alice);
        game.Leave(bearer, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) await StackPending(game);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var forkBearer = (Permanent)fork.State.CopyOf(bearer);

        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.State.PlayerFor(game.Alice), 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }

        forkBearer.Zone.Should().Be(ZoneType.Battlefield);
        forkBearer.Controller.Should().BeSameAs(fork.State.PlayerFor(game.Alice));
        forkBearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        bearer.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 400.7, 702.79a, 702.93a: each keyword checks its own counter, and only the first to resolve finds the card.</summary>
    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(1, 0, 1)]
    [InlineData(0, 1, 1)]
    public async Task PersistAndUndyingOnOneCreatureReturnItOnce(int plus, int minus, int firings)
    {
        using var game = new TestGame();
        var finks = (Permanent)game.Place(game.Alice, "Kitchen Finks");
        EffectDef.GrantKeywords.GrantTo(finks, Keyword);
        if (plus > 0) CountersService.Add(finks, CounterType.PlusOnePlusOne, plus);
        if (minus > 0) CountersService.Add(finks, CounterType.MinusOneMinusOne, minus);

        game.Leave(finks, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(firings);
        await game.ResolveAsync();

        finks.Zone.Should().Be(ZoneType.Battlefield);
        var counters = (Plus: finks.Counters.Count(CounterType.PlusOnePlusOne), Minus: finks.Counters.Count(CounterType.MinusOneMinusOne));
        (counters.Plus + counters.Minus).Should().Be(1);
        if (plus > 0) counters.Minus.Should().Be(1);
        if (minus > 0) counters.Plus.Should().Be(1);
    }

    private static ValueTask KillTogether(TestGame game, Permanent[] bearers) =>
        game.Services.Zones.MoveCardsToAsync([.. bearers.Select(card => new ZoneMove(card, ZoneType.Graveyard))],
            new ResolutionContext(game.Alice, null, game.Context(), []));

    private static Task<bool> StackPending(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}
