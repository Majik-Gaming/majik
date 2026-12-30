using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedEventsInAGameTests
{
    [Fact]
    public async Task InvestigatorCopyWithANewTargetDiscardsFromBothOpponents()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var first = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var second = game.Place(game.Carol, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Bob).QueueFromHand(first);
        game.Script(game.Carol).QueueFromHand(second);
        await game.EnterAsync(game.Alice, "Hostile Investigator");
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var retarget = new ScriptedAgent();
        retarget.QueueTargets([game.Carol]);
        using (game.Game.EnterScope())
        {
            var copy = await OntoTheStack.TryCopyTriggerAsync(stack, entry, game.Alice, game.Services.EventBus,
                game.Context(game.Alice), AgentDecisions.Of(retarget));
            Assert.NotNull(copy);
            Assert.Same(game.Carol, Assert.Single(Assert.Single(copy.ChosenTargets)));
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
    }

    [Theory]
    [InlineData(2, "Heartfire Hero")]
    [InlineData(4, "Heartfire Hero")]
    [InlineData(2, "Seedglaive Mentor")]
    [InlineData(4, "Seedglaive Mentor")]
    public async Task ValiantCountsTheFirstFriendlyAnnouncementOfEachIncarnation(int seats, string name)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        game.Place(game.Alice, "Doubling Season");

        Assert.True(await game.CastAsync(game.Bob, SelfBecomesTargetEventGame.Hold(game, game.Bob), source));
        await game.ResolveAsync();
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        for (var cast = 0; cast < 2; cast++)
        {
            Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice, twice: true), source, source));
            await game.ResolveAsync();
            Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
        }

        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice), source));
        await game.ResolveAsync();
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Alice, turn: 2);
        Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice), source));
        await game.ResolveAsync();
        Assert.Equal(4, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task HeartfireDamageUsesItsLastPowerAndReachesEveryOpponent(int seats, bool negative)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        using (game.Game.EnterScope())
        {
            if (negative)
                source.Counters.Add(CounterType.MinusOneMinusOne, 2);
            else
                source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        }

        var damage = game.Record<DamageDealtEvent>();
        var livesAtEachHit = new List<int[]>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ =>
            livesAtEachHit.Add([.. game.Players.Where(player => player != game.Alice).Select(player => player.LifeTotal)]));
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(negative ? 0 : seats - 1, damage.Count);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.All(damage, hit => Assert.Same(source, hit.SourceCard));
        Assert.All(livesAtEachHit, lives => Assert.All(lives, life => Assert.Equal(16, life)));
        Assert.All(game.Players.Where(player => player != game.Alice),
            opponent => Assert.Equal(negative ? 20 : 16, opponent.LifeTotal));
    }

    [Fact]
    public async Task TargetingHeartfireWithNoAbilitiesUsesTheFirstEvent()
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        game.Place(game.Bob, "Forest", ZoneType.Library);
        var dressDown = game.Enter(game.Bob, "Dress Down");
        Assert.Empty(source.EffectiveAbilities.OfType<TriggeredAbility>());
        await TargetWithOwnSpell(game, source);

        game.Leave(dressDown, ZoneType.Graveyard);
        Assert.NotEmpty(source.EffectiveAbilities.OfType<TriggeredAbility>());
        await TargetWithOwnSpell(game, source);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        game.SetTurn(game.Alice, turn: 2);
        await TargetWithOwnSpell(game, source);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ACreatureThatBecomesHeartfireRemembersItsEarlierTargeting()
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await TargetWithOwnSpell(game, source);

        var hero = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, source, hero);
        Assert.NotEmpty(source.EffectiveAbilities.OfType<TriggeredAbility>());
        await TargetWithOwnSpell(game, source);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        await TargetWithOwnSpell(game, hero);
        Assert.Equal(1, hero.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AForkRemembersWhoTargetedTheCreature()
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        await TargetWithOwnSpell(game, source);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        using var scope = fork.Driver.Open();
        var copied = (Permanent)fork.State.CopyOf(source);
        var next = OntoTheStack.CaptureTargets(fork.State.Players[0], null, [[copied]]);
        Assert.NotNull(next);
        Assert.False(next.FirstOfTurn(copied, byTargetingController: true));
        var opposing = OntoTheStack.CaptureTargets(fork.State.Players[1], null, [[copied]]);
        Assert.NotNull(opposing);
        Assert.True(opposing.FirstOfTurn(copied, byTargetingController: true));
        Assert.False(opposing.FirstOfTurn(copied, byTargetingController: false));
    }

    [Fact]
    public async Task ACancelledAnnouncementDoesNotSpendTheFirstTarget()
    {
        using var game = Table(2);
        var hero = (Permanent)game.Place(game.Alice, "Heartfire Hero");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, growth, hero));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await TargetWithOwnSpell(game, hero);
        Assert.Equal(1, hero.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static async Task TargetWithOwnSpell(TestGame game, Permanent source)
    {
        Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice), source),
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CounteredInvestigationStillUsesTheTurnsOnlyFiring(int seats)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, "Hostile Investigator");
        game.Place(game.Alice, "Doubling Season");
        var discarded = new[] { game.Alice, game.Players[^1] }.Select(player => game.Place(player, "Forest", ZoneType.Hand)).ToArray();
        using (game.Game.EnterScope()) Assert.Equal(2, DiscardChoice.Together(discarded));
        Assert.Single(game.Services.Triggers.QueuedSince(0), trigger => trigger.Source == source);
        await Announce(game);
        var pending = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        Assert.True(await game.CastAsync(game.Bob, stifle, pending));
        await game.ResolveAsync();
        PlayerDiscardsEventGame.Discard(game, game.Bob, 1);
        await game.ResolveAsync();
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");

        game.SetTurn(game.Alice, turn: 2);
        PlayerDiscardsEventGame.Discard(game, game.Bob, 1);
        await game.ResolveAsync();
        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Clue Token"));
    }

    [Fact]
    public async Task SmasherCountersTheCopyAfterBothTargetsNameItAndAfterItLeaves()
    {
        using var game = Table(4);
        var smasher = game.Place(game.Alice, "Reality Smasher");
        Assert.DoesNotContain(smasher.Abilities.OfType<KeywordAbility>(), marker => marker.Keyword == "Ward");
        var caster = game.Players[^1];
        var own = SelfBecomesTargetEventGame.Hold(game, caster, twice: true);
        Assert.True(await game.CastAsync(caster, own, game.Alice, game.Alice));

        var stack = game.Services.Stack;
        game.Script(caster).QueueTargets([smasher]);
        game.Script(caster).QueueTargets([smasher]);
        using (game.Game.EnterScope())
            await SpellCopier.PushCopyOfTopSpellAsync(stack, stack.Top!, AgentDecisions.Of(game.Script(caster)), game.Context(caster), caster);
        var copy = Assert.Single(stack.GetAll().OfType<StackSpell>(), spell => spell.IsCopy);
        Assert.Single(game.Services.Triggers.QueuedSince(0), firing => firing.Source == smasher);
        game.Leave(smasher, ZoneType.Exile);

        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();
        Assert.Same(copy, Assert.Single(countered).CounteredSpell);
    }

    [Fact]
    public async Task AnOpponentsActivatedAbilityCanTargetSmasherWithoutADiscard()
    {
        using var game = Table(2);
        var smasher = (Permanent)game.Place(game.Alice, "Reality Smasher");
        var mage = (Permanent)game.Place(game.Bob, "Blinding Mage");
        mage.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "W");
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(mage.Abilities.OfType<ActivatedAbility>()), smasher));
        Assert.Empty(game.Services.Triggers.QueuedSince(0));
        await game.ResolveAsync();
        Assert.True(smasher.IsTapped);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task SmasherOffersTheDiscardEvenWhenTheSpellCantBeCountered(int seats, bool pay)
    {
        using var game = Table(seats);
        var smasher = game.Place(game.Alice, "Reality Smasher");
        var caster = game.Players[^1];
        var spell = SelfBecomesTargetEventGame.Hold(game, caster, uncounterable: true);
        var spare = game.Place(caster, "Forest", ZoneType.Hand);
        game.Script(caster).QueueYesNo(pay);
        game.Script(caster).QueueFromHand(spare);
        Assert.True(await game.CastAsync(caster, spell, smasher));
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Empty(countered);
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Hand, spare.Zone);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact]
    public async Task ReadingOneHundredTargetAnnouncementsNeedsNoExtraAllocation()
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, "Heartfire Hero");
        for (var index = 0; index < 20; index++)
        {
            game.Place(game.Alice, "Forest");
            game.Place(game.Bob, "Forest", ZoneType.Hand);
        }
        var events = game.Record<TargetsChosenEvent>();
        Assert.True(await game.CastAsync(game.Alice, SelfBecomesTargetEventGame.Hold(game, game.Alice, twice: true), source, source));
        var announcement = Assert.Single(events);
        Assert.Equal(2, announcement.Targets.Count);
        var ability = Assert.Single(source.Abilities.OfType<TriggeredAbility>(),
            trigger => trigger.Condition is PermanentsBecomeTargetsCondition);
        var condition = Assert.IsType<PermanentsBecomeTargetsCondition>(ability.Condition);
        Assert.Equal(1, condition.Count(announcement, ability));

        var matches = 0;
        AllocationMeasurement.MeasureBytes(() =>
        {
            matches = 0;
            for (var index = 0; index < 100; index++) matches += condition.Count(announcement, ability);
        }).AtMost(0, "100 reads of a repeated target on a full table");
        Assert.Equal(100, matches);
    }

    [Fact]
    public async Task FiveCardsAreCastInASeededFourSeatBotGame()
    {
        const int seed = 41;
        var lands = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(lands, lands, lands, seed, dave: lands, playersGame: true);
        var cards = new[]
        {
            game.Place(game.Alice, "Heartfire Hero", ZoneType.Hand),
            game.Place(game.Bob, "Hostile Investigator", ZoneType.Hand),
            game.Place(game.Carol, "Seedglaive Mentor", ZoneType.Hand),
            game.Place(game.Players[^1], "Reality Smasher", ZoneType.Hand),
            game.Place(game.Alice, "Fireblade Charger", ZoneType.Hand),
        };
        game.Place(game.Bob, "Bridge from Below", ZoneType.Graveyard);
        game.Place(game.Bob, "Giant Growth", ZoneType.Hand);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, index % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + index, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Mountain", "Mountain", "Plains", "Swamp", "Forest", "Wastes" }) game.Place(player, land);
            game.Place(player, "Grizzly Bears");
            game.Place(player, "Forest", ZoneType.Hand);
        }

        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayOnAsync(game.Carol, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }

    private static TestGame Table(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null,
        playersGame: true);

    private static async Task Announce(TestGame game) =>
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}
