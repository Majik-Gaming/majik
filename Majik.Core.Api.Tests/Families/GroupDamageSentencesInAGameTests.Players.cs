using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Groups of a player the event names: "that player" of combat damage and "defending player" of an attack
/// (CR 603.2, 508.5, 508.5a), with "you may" asked once for the whole group (CR 603.5).</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    private static Permanent Attacker(TestGame game, string name)
    {
        var card = (Permanent)Generated(game, name, game.Alice, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        // The turn draws (CR 504.1).
        game.Place(game.Alice, "Forest", ZoneType.Library);
        return card;
    }

    private static Permanent[] OneEach(TestGame game, bool flying = false) => game.Players.Select(player => Fixture(game,
        player, flying
            ? CardDefinition.Creature("Flyer " + player.Name, "", 1, 30).WithKeyword("Flying")
            : CardDefinition.Creature("Fixture " + player.Name, "", 1, 30))).ToArray();

    // Marked damage is gone after a whole turn (CR 514.2), so the events are read.
    private static int Dealt(IEnumerable<DamageDealtEvent> hits, ICard creature) =>
        hits.Where(hit => hit.DamageType == DamageType.Ability && ReferenceEquals(hit.TargetCard, creature))
            .Sum(hit => hit.Amount);

    private static void OnlyTheirs(IReadOnlyList<DamageDealtEvent> hits, Permanent[] creatures, Player theirs, int amount)
    {
        foreach (var creature in creatures)
            Assert.Equal(ReferenceEquals(creature.Controller, theirs) ? amount : 0, Dealt(hits, creature));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShockmawDragonBurnsTheCreaturesOfThePlayerItHit(int seats)
    {
        using var game = Table(seats);
        var dragon = Attacker(game, "Shockmaw Dragon");
        var foe = game.Players[^1];
        var creatures = OneEach(game);
        var walker = Walker(game, foe);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, foe)]));
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(16, foe.LifeTotal);
        OnlyTheirs(hits, creatures, foe, 1);
        Assert.Equal(30, walker.Counters.Count(CounterType.Loyalty));
    }

    /// <summary>Swathcutter Giant ruling of 2018-10-05: the controller of an attacked planeswalker is the defending
    /// player.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task SwathcutterGiantBurnsOnlyTheDefendingPlayersCreatures(int seats, bool atAPlaneswalker)
    {
        using var game = Table(seats);
        var giant = Attacker(game, "Swathcutter Giant");
        var foe = game.Players[^1];
        var creatures = OneEach(game);
        var walker = Walker(game, foe);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, atAPlaneswalker ? walker : foe)]));
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        OnlyTheirs(hits, creatures, foe, 1);
        Assert.False(giant.IsTapped);
        Assert.Single(hits, hit => hit.DamageType == DamageType.Ability && hit.TargetCard is not null);
        Assert.Equal(atAPlaneswalker ? (20, 25) : (15, 30), (foe.LifeTotal, walker.Counters.Count(CounterType.Loyalty)));
    }

    /// <summary>CR 800.4a, 608.2h: a player who left the game has no creatures, and nobody stands in for them.</summary>
    [Theory]
    [InlineData("Swathcutter Giant", StepStateType.DeclareAttackers)]
    [InlineData("Shockmaw Dragon", StepStateType.CombatDamage)]
    public async Task APlayerWhoLeftTheGameHasNoGroup(string name, StepStateType step)
    {
        using var game = Table(4);
        var attacker = Attacker(game, name);
        var foe = game.Players[^1];
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, foe)]));
        var left = false;
        game.Script(game.Alice).QueuePriorityAt(step, context =>
        {
            left = true;
            _ = game.Game.ConcedeWhenNextChecked(foe);
            return PriorityAction.Pass;
        });
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.True(left);
        Assert.True(foe.HasLost);
        Assert.DoesNotContain(hits, hit => hit.DamageType == DamageType.Ability);
        Assert.All(creatures.Take(3), creature => Assert.Equal(0, Dealt(hits, creature)));
    }

    /// <summary>CR 603.4: the graveyard is asked when the creature attacks and again as the ability resolves (Gouged
    /// Zealot ruling of 2021-06-18).</summary>
    [Theory]
    [InlineData(2, 4, false)]
    [InlineData(4, 4, false)]
    [InlineData(2, 3, false)]
    [InlineData(4, 3, false)]
    [InlineData(2, 4, true)]
    [InlineData(4, 4, true)]
    public async Task GougedZealotNeedsFourCardTypesBothTimes(int seats, int types, bool lostInResponse)
    {
        using var game = Table(seats);
        var zealot = Attacker(game, "Gouged Zealot");
        var cards = new[] { "Forest", "Llanowar Elves", "Sol Ring", "Lightning Bolt" }.Take(types)
            .Select(name => game.Place(game.Alice, name, ZoneType.Graveyard)).ToArray();
        var foe = game.Players[^1];
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(zealot, foe)]));
        if (lostInResponse)
            game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.Alice.Zones.Graveyard.RemoveCard(cards[^1]);
                return PriorityAction.Pass;
            });
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(16, foe.LifeTotal);
        OnlyTheirs(hits, creatures, foe, types == 4 && !lostInResponse ? 1 : 0);
        Assert.DoesNotContain(hits, hit => ReferenceEquals(hit.TargetCard, zealot));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task RoninCliffriderAsksOnceForTheWholeGroup(int seats, bool accepts)
    {
        using var game = Table(seats);
        var ronin = Attacker(game, "Ronin Cliffrider");
        var foe = game.Players[^1];
        var creatures = OneEach(game);
        var second = Sturdy(game, foe, "Second Blocker");
        game.Script(game.Alice).QueueYesNo(accepts);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ronin, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(second, ronin)]));
        var hits = game.Record<DamageDealtEvent>();
        var strikes = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(accepts ? 2 : 0, hits.Count(hit => hit.DamageType == DamageType.Ability));
        // Bushido 1: the blocked 2/2 deals 3.
        Assert.Equal(3, Assert.Single(strikes, hit => ReferenceEquals(hit.TargetCard, second)).Amount);
        OnlyTheirs(hits, creatures, foe, accepts ? 1 : 0);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ScaldingSalamanderSparesFlyersAndResolvesBeforeBlockers(int seats, bool accepts)
    {
        using var game = Table(seats);
        var salamander = Attacker(game, "Scalding Salamander");
        var foe = game.Players[^1];
        var walking = OneEach(game);
        var flying = OneEach(game, flying: true);
        game.Script(game.Alice).QueueYesNo(accepts);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(salamander, foe)]));
        var hits = game.Record<DamageDealtEvent>();
        // Salamander ruling of 2004-10-04.
        var step = StepStateType.Untap;
        game.Services.EventBus.Subscribe<StepStartedEvent>(started => step = started.StepType);
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit => Assert.Equal(StepStateType.DeclareAttackers, step));

        await game.RunTurnAsync(game.Alice);

        OnlyTheirs(hits, walking, foe, accepts ? 1 : 0);
        Assert.All(flying, flyer => Assert.Equal(0, Dealt(hits, flyer)));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task SliceAndDiceMaySweepWhenCycledAndDrawsEitherWay(int seats, bool accepts)
    {
        using var game = Table(seats);
        var slice = Generated(game, "Slice and Dice", game.Alice);
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueYesNo(accepts);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(slice.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling))));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Hand), (slice.Zone, top.Zone));
        Assert.Equal(accepts ? seats : 0, hits.Count);
        Assert.All(creatures, creature => Assert.Equal(accepts ? 1 : 0, creature.MarkedDamage));
    }

    /// <summary>Slice and Dice ruling of 2022-12-08: the trigger is apart from the cycling ability, so countering it
    /// leaves the draw (CR 702.29c).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SliceAndDiceWithItsTriggerCounteredStillDraws(int seats)
    {
        using var game = Table(seats);
        var slice = Generated(game, "Slice and Dice", game.Alice);
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.Place(game.Bob, "Island");
        var creatures = OneEach(game);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            game.Script(game.Bob).QueueTargets([context.Stack.Top!]);
            return new PriorityAction.CastSpell(stifle, []);
        });
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(slice.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling))));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Hand), (stifle.Zone, top.Zone));
        Assert.Empty(hits);
        Assert.All(creatures, creature => Assert.Equal(0, creature.MarkedDamage));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SliceAndDiceCastDealsFourToEveryCreature(int seats)
    {
        using var game = Table(seats);
        var slice = Generated(game, "Slice and Dice", game.Alice);
        var creatures = OneEach(game);

        game.AddMana(game.Alice, "RRRRRR");
        Assert.True(await game.CastAsync(game.Alice, slice));
        await game.ResolveAsync();

        Assert.All(creatures, creature => Assert.Equal(4, creature.MarkedDamage));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForerunnerOfTheEmpiresMayDamageEachCreatureWhenADinosaurEnters(bool accepts)
    {
        using var game = Table(2);
        game.SetTurn(game.Bob);
        var forerunner = Generated(game, "Forerunner of the Empire", game.Alice, ZoneType.Battlefield);
        var other = Sturdy(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        var witness = CardDefinition.Creature("Fixture Dinosaur", "{6}", 6, 6).WithSubtype(CardSubtype.Dinosaur).Build();
        var opponentDinosaur = await game.EnterAsync(game.Bob, DefinitionBuild.Build(witness, game.Bob));
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        game.Script(game.Alice).QueueYesNo(accepts);
        var dinosaur = await game.EnterAsync(game.Alice, DefinitionBuild.Build(witness, game.Alice));
        Assert.Same(forerunner, Assert.Single(game.Services.Triggers.WaitingOrDelayed).Source);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        if (!accepts)
        {
            Assert.Empty(hits);
            return;
        }
        Assert.Equal(4, hits.Count);
        Assert.All(hits, hit => Assert.Equal(1, hit.Amount));
        Assert.Contains(hits, hit => hit.TargetCard == forerunner);
        Assert.Contains(hits, hit => hit.TargetCard == other);
        Assert.Contains(hits, hit => hit.TargetCard == dinosaur);
        Assert.Contains(hits, hit => hit.TargetCard == opponentDinosaur);
    }
}
