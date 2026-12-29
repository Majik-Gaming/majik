using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class ConspiracyTheoristInAGameTests
{
    private const string Theorist = "Conspiracy Theorist";

    [Fact]
    public async Task TwoNonlands_TriggerOnce_AndTheChosenCardCanBeCast()
    {
        using var game = NewGame();
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        var unrelated = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromPile(options =>
        {
            options.Should().BeEquivalentTo(new[] { memnite, bears });
            return bears;
        });

        await Loot(game, game.Alice, memnite, bears);

        fired.Should().ContainSingle(e => IsTheorist(e.Ability));
        moves.Should().ContainSingle(e => ReferenceEquals(e.Card, bears)
            && e.FromZone == ZoneType.Graveyard && e.ToZone == ZoneType.Exile);
        memnite.Zone.Should().Be(ZoneType.Graveyard);
        unrelated.Zone.Should().Be(ZoneType.Graveyard);
        game.AddMana(game.Alice, "1G");
        (await game.ActAsync(game.Alice, CastFromExile(bears))).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task OnlyTheNonlandStillInTheGraveyardIsEligible()
    {
        using var game = NewGame();
        var other = Hand(game, game.Alice, "Plains");
        var memnite = Hand(game, game.Alice, "Memnite");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromPile(_ => throw new InvalidOperationException("Only one card is eligible."));

        await Loot(game, game.Alice, other, memnite);

        fired.Should().ContainSingle(e => IsTheorist(e.Ability));
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
        other.Zone.Should().Be(ZoneType.Graveyard);
        other.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeylineDiscardsStillTrigger_WhileLandOnlyDiscardsDoNot(bool leyline)
    {
        using var game = NewGame();
        if (leyline) await game.EnterAsync(game.Bob, "Leyline of the Void");
        var first = Hand(game, game.Alice, leyline ? "Memnite" : "Plains");
        var second = Hand(game, game.Alice, leyline ? "Grizzly Bears" : "Island");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        await Loot(game, game.Alice, first, second);

        fired.Count(e => IsTheorist(e.Ability)).Should().Be(leyline ? 1 : 0);
        first.Zone.Should().Be(leyline ? ZoneType.Exile : ZoneType.Graveyard);
        second.Zone.Should().Be(first.Zone);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        first.RuntimeExileCastAllowedCaster.Should().BeNull();
        second.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    public async Task SeparateDiscardsGiveSeparateOptionalTriggers()
    {
        using var game = NewGame();
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);

        foreach (var card in new[] { memnite, bears })
        {
            game.Script(game.Alice).QueueFromHand(card);
            await game.EnterAsync(game.Alice, "Fear of Missing Out");
            await game.ResolveAsync();
        }

        fired.Count(e => IsTheorist(e.Ability)).Should().Be(2);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(2);
        memnite.Zone.Should().Be(ZoneType.Graveyard);
        bears.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task ItsAttackDiscardTriggersThePayoff()
    {
        using var game = NewGame();
        var theorist = (Creature)game.Alice.Zones.Battlefield.GetCards().Single();
        var memnite = Hand(game, game.Alice, "Memnite");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(theorist, game.Bob)]));
        game.Script(game.Alice).QueueFromHand(memnite);
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        fired.Should().ContainSingle(e => IsTheorist(e.Ability) && e.Ability.Condition.EventType == typeof(DiscardedEvent));
        memnite.Zone.Should().Be(ZoneType.Exile);
        memnite.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    public async Task ThreeSeats_TheNewControllerChoosesOnTheActivePlayersTurn_AndPermissionExpires()
    {
        using var game = NewGame(threeSeats: true);
        var theorist = (Permanent)game.Alice.Zones.Battlefield.GetCards().Single();
        theorist.ChangeController(game.Carol);
        var memnite = Hand(game, game.Carol, "Memnite");
        var bears = Hand(game, game.Carol, "Grizzly Bears");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Carol).QueueYesNo(true);
        game.Script(game.Carol).QueueFromPile(options =>
        {
            options.Should().BeEquivalentTo(new[] { memnite, bears });
            return memnite;
        });
        var tourach = Hand(game, game.Alice, "Tourach, Dread Cantor");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1BBB");
        game.Script(game.Alice).QueueTargets([game.Carol]);

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(tourach, [],
            AdditionalCosts: [TourachDreadCantorFactory.BuildAdditionalCost(tourach)]))).Should().BeTrue();
        await game.ResolveAsync();

        fired.Should().ContainSingle(e => IsTheorist(e.Ability));
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Carol);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();

        var cast = CastFromExile(memnite);
        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(game.Carol);

        memnite.Zone.Should().Be(ZoneType.Exile);
        memnite.RuntimeExileCastAllowedCaster.Should().BeNull();
        (await game.ActAsync(game.Carol, cast)).Should().BeFalse();
    }

    [Fact]
    public async Task TheFiringSurvivesItsSourceLeaving_AndIgnoresACardThatLeftAndReturned()
    {
        using var game = NewGame();
        var theorist = game.Alice.Zones.Battlefield.GetCards().Single();
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        var memnite = Hand(game, game.Alice, "Memnite");
        var acted = false;
        OnTheStack(game, () =>
        {
            acted = true;
            game.Services.Zones.MoveCard(theorist, ZoneType.Battlefield, ZoneType.Hand, controller: game.Alice);
            game.Services.Zones.MoveCard(bears, ZoneType.Graveyard, ZoneType.Hand, controller: game.Alice);
            game.Services.Zones.MoveCard(bears, ZoneType.Hand, ZoneType.Graveyard, controller: game.Alice);
        });
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromPile(_ => throw new InvalidOperationException("The returned card is a new object."));

        await Loot(game, game.Alice, bears, memnite);

        acted.Should().BeTrue();
        theorist.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task ACloneTracksItsOwnControllersDiscard()
    {
        using var game = NewGame();
        game.Script(game.Bob).QueueFromPile(game.Alice.Zones.Battlefield.GetCards().Single());
        game.Script(game.Bob).QueueYesNo(true);
        var clone = await game.EnterAsync(game.Bob, "Clone");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var memnite = Hand(game, game.Bob, "Memnite");
        var bears = Hand(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueFromPile(bears);

        await Loot(game, game.Bob, memnite, bears);

        fired.Should().ContainSingle().Which.Ability.Source.Should().BeSameAs(clone);
        bears.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Bob);
        memnite.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public Task AGameForkUsesItsOwnDiscardObjects() => CheckGameFork(withPendingTrigger: false);

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public Task AGameForkResolvesAPendingBatch() => CheckGameFork(withPendingTrigger: true);

    private static async Task CheckGameFork(bool withPendingTrigger)
    {
        using var game = NewGame();
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        var charm = Hand(game, game.Alice, "Izzet Charm");
        game.SetTurn(game.Alice);

        var agents = new Dictionary<Player, ScriptedAgent>();
        SandboxGame Fork() => SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);

        SandboxGame? fork;
        if (withPendingTrigger)
        {
            fork = null;
            OnTheStack(game, () => fork = Fork());
            game.Script(game.Alice).QueueYesNo(false);
            await Loot(game, game.Alice, memnite, bears, charm);
        }
        else
        {
            fork = Fork();
        }

        fork.Should().NotBeNull();
        using (fork!.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copyMemnite = (Card)fork.State.CardMap[memnite.InstanceId];
            var copyBears = (Card)fork.State.CardMap[bears.InstanceId];
            agents[alice].QueueYesNo(true);
            agents[alice].QueueFromPile(copyBears);
            if (!withPendingTrigger)
            {
                StartingMana.AddManaToPool(alice, ManaCost.Parse("UR"));
                ScriptLoot(agents[alice], copyMemnite, copyBears);
                (await fork.Driver.ActAsync(alice,
                    new PriorityAction.CastSpell((Card)fork.State.CardMap[charm.InstanceId], []))).Should().BeTrue();
            }

            await fork.Driver.PriorityRoundAsync();

            copyBears.RuntimeExileCastAllowedCaster.Should().BeSameAs(alice);
            copyMemnite.Zone.Should().Be(ZoneType.Graveyard);
        }

        bears.Zone.Should().Be(withPendingTrigger ? ZoneType.Graveyard : ZoneType.Hand);
        bears.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    /// <summary>CR 400.7k, 702.35a — the madness ability and the Theorist's trigger are ordered by their
    /// controller. With the madness ability resolving first and the cast declined, the Theorist finds Fiery
    /// Temper in the graveyard with Memnite; resolving first itself, it finds only Memnite.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [DeckValidation.Validates(Theorist, 2)]
    public async Task ADeclinedMadnessCard_CanBeChosenOnlyAfterItsAbilityResolves(bool madnessFirst)
    {
        using var game = NewGame();
        var temper = Hand(game, game.Alice, "Fiery Temper");
        var memnite = Hand(game, game.Alice, "Memnite");
        IReadOnlyList<ICard>? offered = null;
        var agent = game.Script(game.Alice);
        // CR 603.3b — the last listed goes on top and resolves first.
        agent.QueueTriggerOrder(waiting => waiting.OrderBy(t => IsTheorist(t) == madnessFirst ? 0 : 1).ToList());
        agent.QueueYesNo(true);
        if (madnessFirst)
        {
            agent.QueueFromPile(options =>
            {
                offered = options;
                return temper;
            });
        }
        // {R} is left after the loot, so the madness cast can be made, and is declined.
        game.AddMana(game.Alice, "R");
        agent.QueueMode(2);
        agent.QueueMode(1);

        game.SetTurn(game.Alice);
        var charm = Hand(game, game.Alice, "Izzet Charm");
        game.AddMana(game.Alice, "UR");
        agent.QueueFromHand(temper);
        agent.QueueFromHand(memnite);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue();
        await game.ResolveAsync();
        agent.TargetRequestsSeen.Should().BeEmpty("Izzet Charm's draw-and-discard mode has no target");

        if (!madnessFirst)
        {
            memnite.Zone.Should().Be(ZoneType.Exile);
            memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
            temper.Zone.Should().Be(ZoneType.Graveyard);
            return;
        }

        offered.Should().BeEquivalentTo(new[] { temper, memnite });
        temper.Zone.Should().Be(ZoneType.Exile);
        game.AddMana(game.Alice, "2R");
        agent.QueueTargets([game.Bob]);
        (await game.ActAsync(game.Alice, CastFromExile(temper))).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(17);
        temper.WasCastForMadnessCost.Should().BeFalse("it was cast for its mana cost");
    }

    private static TestGame NewGame(bool threeSeats = false)
    {
        var game = new TestGame(carol: threeSeats ? new() : null);
        foreach (var seat in game.Players)
            for (var i = 0; i < 8; i++)
                game.Place(seat, "Plains", ZoneType.Library);
        game.Place(game.Alice, Theorist);
        return game;
    }

    private static Card Hand(TestGame game, Player seat, string name) =>
        (Card)game.Place(seat, name, ZoneType.Hand);

    private static bool IsTheorist(ITriggeredAbility ability) => (ability.Source as ICard)?.Name == Theorist;

    private static PriorityAction.CastSpell CastFromExile(Card card) =>
        new(card, [], AlternativeCost: new ExileCastAlternativeCost(Theorist, card.RuntimeExileCastCost!));

    private static void OnTheStack(TestGame game, Action respond)
    {
        void Queue() => game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (game.Services.Stack.GetAll().OfType<ITriggeredAbility>().Any(IsTheorist)) respond();
            else Queue();
            return PriorityAction.Pass;
        });
        Queue();
    }

    private static async Task Loot(TestGame game, Player seat, Card first, Card second, Card? charm = null)
    {
        charm ??= Hand(game, seat, "Izzet Charm");
        game.SetTurn(seat);
        game.AddMana(seat, "UR");
        ScriptLoot(game.Script(seat), first, second);
        (await game.CastAsync(seat, charm)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static void ScriptLoot(ScriptedAgent agent, Card first, Card second)
    {
        agent.QueueFromHand(first);
        agent.QueueFromHand(second);
        agent.QueueMode(2);
    }
}
