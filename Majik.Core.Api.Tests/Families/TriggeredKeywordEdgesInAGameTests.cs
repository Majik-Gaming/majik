using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Persist, mentor and dethrone when the board changes between the event and the resolution, and what both bots
/// expect of a creature that would be exiled instead of returning.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TriggeredKeywordEdgesInAGameTests
{
    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Forest", 10).ToArray());

    private static TestGame Table(int seed = 1) => new(Seat, Seat, Seat, seed, dave: Seat);

    /// <summary>CR 702.134a, 608.2b, 608.2h. The pupil has power 2, the mentor 4.</summary>
    [Theory]
    [InlineData("mentor shrinks to equal power", 0)]
    [InlineData("mentor shrinks and dies", 0)]
    [InlineData("mentor dies and returns smaller", 1)]
    [InlineData("mentor is no creature", 0)]
    [InlineData("pupil leaves", 0)]
    public async Task MentorComparesWithThePowerItsSourceHasOrLastHad(string change, int expected)
    {
        using var game = Table();
        var you = game.Alice;
        var foe = game.Bob;
        var mentor = (Permanent)game.Place(you, "Barging Sergeant");
        var pupil = (Permanent)game.Place(you, "Grizzly Bears");
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(mentor, foe), new(pupil, foe)]));
        script.QueueTargets([pupil]);
        var changed = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), t => t.KeywordName == "Mentor");
            switch (change)
            {
                case "mentor shrinks to equal power":
                    game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(mentor, -2, 0));
                    break;
                case "mentor shrinks and dies":
                    game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(mentor, -2, 0));
                    game.Leave(mentor, ZoneType.Graveyard);
                    break;
                case "mentor dies and returns smaller":
                    game.Leave(mentor, ZoneType.Graveyard);
                    game.Services.Zones.MoveCard(mentor, ZoneType.Graveyard, ZoneType.Battlefield);
                    CountersService.Add(mentor, CounterType.MinusOneMinusOne, 3);
                    break;
                case "mentor is no creature":
                    game.Services.Effects.Register(TypeEffects.NotACreature(mentor));
                    break;
                default:
                    game.Leave(pupil, ZoneType.Hand);
                    break;
            }
            changed = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(changed);
        Assert.Equal(expected, pupil.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 702.134b. Two mentors, each with its own legal targets: the 1/1 may mentor nothing but a 0-power creature.</summary>
    [Fact]
    public async Task EachMentorLooksForItsOwnSmallerAttacker()
    {
        using var game = Table();
        var you = game.Alice;
        var big = (Permanent)game.Place(you, "Barging Sergeant");
        var small = (Permanent)game.Place(you, "Goblin Banneret");
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(big, game.Bob), new(small, game.Carol)]));
        script.OtherTargets = request => request.LegalCandidates.Take(1).ToArray();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(1, small.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, big.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, firings.Count(e => e.Ability is TriggeredAbility { KeywordName: "Mentor" }));
        Assert.Same(small, Assert.Single(Assert.Single(script.TargetRequestsSeen).LegalCandidates));
    }

    /// <summary>CR 702.105a. Every player counts among those compared, the attacker's controller too.</summary>
    [Theory]
    [InlineData("all tied", 1)]
    [InlineData("you lead", 0)]
    [InlineData("another leads", 0)]
    [InlineData("the attacked player leads", 1)]
    [InlineData("the attacked player gains the lead later", 0)]
    [InlineData("the attacked player leaves", 1)]
    public async Task DethroneComparesEveryPlayersLifeAsItAttacks(string change, int expected)
    {
        using var game = Table();
        var you = game.Alice;
        var foe = game.Bob;
        var bearer = (Permanent)game.Place(you, "Enraged Revolutionary");
        if (change is "you lead" or "the attacked player gains the lead later") you.GainLife(5);
        if (change == "another leads") game.Carol.GainLife(5);
        if (change == "the attacked player leads") foe.GainLife(5);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(bearer, foe)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (change == "the attacked player gains the lead later") foe.GainLife(30);
            if (change == "the attacked player leaves") foe.LoseLife(foe.LifeTotal);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(expected, bearer.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 400.7, 603.10a, 707.2. The card returns, not what it was a copy of; no card, no return.</summary>
    [Theory]
    [InlineData("the clone dies", true)]
    [InlineData("the graveyard is emptied in response", false)]
    [InlineData("it has a -1/-1 counter", false)]
    public async Task ACopyOfAPersistCreatureReturnsOnceAsItsOwnCard(string change, bool returns)
    {
        using var game = Table();
        var you = game.Alice;
        var original = (Permanent)game.Place(game.Bob, "Safehold Elite");
        for (var entry = 0; entry < 2; entry++) // it copies the same creature again as it returns
            game.Script(you).QueueChoice(_ => [original]);
        var clone = (Permanent)await game.EnterAsync(you, "Clone");
        await game.ResolveAsync();
        Assert.Equal(2, clone.GetEffectivePower());
        Assert.Single(clone.EffectiveAbilities.OfType<TriggeredAbility>(), t => t.KeywordName == "Persist");
        if (change == "it has a -1/-1 counter") CountersService.Add(clone, CounterType.MinusOneMinusOne);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        game.Leave(clone, ZoneType.Graveyard);
        if (change == "the graveyard is emptied in response") game.Services.Zones.MoveCard(clone, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(change == "it has a -1/-1 counter" ? 0 : 1,
            firings.Count(e => e.Ability is TriggeredAbility { KeywordName: "Persist" }));
        Assert.Equal(returns, clone.IsPresentOnBattlefield);
        if (returns) Assert.Equal(1, clone.Counters.Count(CounterType.MinusOneMinusOne));
    }

    /// <summary>CR 614.6, 700.4. A creature that is exiled instead of dying does not return: neither bot trades it away as if it did.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task NoBotCountsOnAReturnThatAReplacementPrevents(bool clientBot, bool exiled)
    {
        using var game = Table();
        var you = game.Alice;
        var bearer = (Permanent)game.Place(you, "Kitchen Finks");
        if (exiled) game.Place(game.Carol, "Rest in Peace");
        var attacker = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, you)]));
        game.SetAgent(you, clientBot ? BotSeat.Create(you, "Default", 3, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));

        await game.RunTurnAsync(game.Bob);

        // A 3/2 for a 2/2 is a trade worth making only when the 3/2 comes back.
        Assert.True(bearer.IsPresentOnBattlefield);
        Assert.Equal(exiled ? 0 : 1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(exiled ? ZoneType.Battlefield : ZoneType.Graveyard, attacker.Zone);
    }
}
