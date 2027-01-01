using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TargetingBeforePaymentTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ReturningADragonDuringPaymentDoesNotCauseTheOpponentsTrigger(bool cast, int seats)
    {
        using var game = Table(seats);
        var actor = game.Players[^1];
        var dragon = game.Place(game.Alice, "Shivan Dragon");
        var sower = await StealAsync(game, actor, dragon);
        var regent = game.Place(game.Alice, "Thunderbreak Regent");
        var leyline = game.Place(game.Alice, "Leyline of Combustion");
        var action = PositionAction(game, actor, dragon, cast);
        var targets = game.Record<TargetsChosenEvent>();
        var damage = game.Record<DamageDealtEvent>();
        game.Script(actor).QueueChoice(choices =>
        {
            Assert.Same(actor, dragon.Controller);
            Assert.Empty(targets);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            Assert.Contains(sower, choices);
            return [sower];
        });

        Assert.True(await game.ActAsync(actor, action));
        Assert.Same(game.Alice, dragon.Controller);
        Assert.Equal(ZoneType.Graveyard, sower.Zone);
        Assert.Single(targets);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.DoesNotContain(damage, hit => hit.SourceCard == regent || hit.SourceCard == leyline);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADragonThatStopsBeingYoursDuringPaymentStillTriggersForTheFourthSeat(bool cast)
    {
        using var game = Table(4);
        var actor = game.Players[3];
        var dragon = game.Place(game.Bob, "Shivan Dragon");
        var sower = await StealAsync(game, game.Alice, dragon);
        await StealAsync(game, actor, sower);
        Assert.Same(actor, sower.Controller);
        Assert.Same(game.Alice, dragon.Controller);

        var regent = game.Place(game.Alice, "Thunderbreak Regent");
        var cutthroat = game.Place(actor, "Zulaport Cutthroat");
        var action = PositionAction(game, actor, dragon, cast);
        var targets = game.Record<TargetsChosenEvent>();
        var damage = game.Record<DamageDealtEvent>();
        var added = game.Record<StackObjectAddedEvent>();
        game.Script(actor).QueueChoice(_ => [sower]);

        Assert.True(await game.ActAsync(actor, action));
        Assert.Same(game.Bob, dragon.Controller);
        var targeting = Assert.Single(targets);
        Assert.Same(actor, targeting.StackObject.Controller);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(),
            pending => ReferenceEquals(pending.Source, regent));
        Assert.Same(game.Alice, firing.Controller);
        Assert.Same(actor, firing.TriggeringPlayer);

        await game.ResolveAsync();
        var hit = Assert.Single(damage, e => e.SourceCard == regent);
        Assert.Same(actor, hit.TargetPlayer);
        Assert.Equal(3, hit.Amount);
        Assert.Equal(new Card[] { cutthroat, regent },
            added.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(pending => pending.Source));
        Assert.Equal(new[] { 19, 19, 19, 18 }, game.Players.Select(p => p.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReversedTargetingAnnouncementDoesNotSpendValiant(bool cast)
    {
        using var game = Table(2);
        var hero = game.Place(game.Bob, "Heartfire Hero");
        var fodder = game.Place(game.Bob, "Grizzly Bears");
        var spare = game.Place(game.Bob, "Grizzly Bears");
        var targets = game.Record<TargetsChosenEvent>();
        var action = PositionAction(game, game.Bob, hero, cast);
        var reachedCost = false;
        game.Script(game.Bob).QueueChoice(_ =>
        {
            reachedCost = true;
            throw new CastCancelledException();
        });

        var accepted = await AttemptAsync(game, game.Bob, action);
        Assert.False(accepted);
        Assert.True(reachedCost);
        Assert.Empty(targets);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, spare.Zone);

        game.Script(game.Bob).QueueTargets([hero]);
        game.Script(game.Bob).QueueChoice(_ => [fodder]);
        Assert.True(await game.ActAsync(game.Bob, action));
        Assert.Single(targets);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(hero, firing.Source);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReversedChoiceLeavesTheEarlierFiringsCreatureUnchanged(int seats)
    {
        using var game = Table(seats);
        var actor = game.Players[^1];
        game.SetTurn(actor);
        var original = Assert.IsAssignableFrom<Creature>(game.Place(game.Alice, "Grizzly Bears"));
        var later = Assert.IsAssignableFrom<Creature>(game.Place(game.Alice, "Llanowar Elves"));
        game.Place(game.Alice, "Pawpatch Recruit");
        // One answer: the firing of the reversed activation must never ask for a second.
        game.Script(game.Alice).QueueTargets([later]);
        var bombardment = game.Place(actor, "Goblin Bombardment");
        var ability = Assert.Single(bombardment.Abilities.OfType<IActivatedAbility>());
        game.Place(actor, "Grizzly Bears");
        game.Place(actor, "Grizzly Bears");
        game.AddMana(actor, "G");
        var announcements = game.Record<TargetsChosenEvent>();

        Assert.True(await game.CastAsync(actor, game.Place(actor, "Giant Growth", ZoneType.Hand), original));
        game.Script(actor).QueueTargets([later]);
        var reachedCost = false;
        game.Script(actor).QueueChoice(_ =>
        {
            reachedCost = true;
            throw new CastCancelledException();
        });
        Assert.False(await AttemptAsync(game, actor, new PriorityAction.ActivateAbility(ability, [])));
        Assert.True(reachedCost);
        // The spell's and the Recruit's own trigger's (CR 603.3d): the reversed activation announced none.
        Assert.Equal(2, announcements.Count);

        await game.ResolveAsync();
        Assert.Equal(0, original.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, later.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static async Task<Card> StealAsync(TestGame game, Player thief, Card target)
    {
        game.SetTurn(thief);
        game.Script(thief).QueueTargets([target]);
        var sower = game.Enter(thief, "Sower of Temptation");
        await game.ResolveAsync();
        Assert.Same(thief, target.Controller);
        return sower;
    }

    private static PriorityAction PositionAction(TestGame game, Player actor, Card target, bool cast)
    {
        game.SetTurn(actor);
        game.Script(actor).QueueTargets([target]);
        if (cast)
        {
            game.AddMana(actor, "B");
            return new PriorityAction.CastSpell(game.Place(actor, "Bone Splinters", ZoneType.Hand), []);
        }

        var bombardment = game.Place(actor, "Goblin Bombardment");
        var ability = Assert.Single(bombardment.Abilities.OfType<IActivatedAbility>());
        return new PriorityAction.ActivateAbility(ability, []);
    }

    private static async Task<bool> AttemptAsync(TestGame game, Player actor, PriorityAction action)
    {
        try { return await game.ActAsync(actor, action); }
        catch (CastCancelledException) { return false; }
    }
}
