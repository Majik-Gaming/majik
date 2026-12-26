using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class SbaPassInAGameTests
{
    // CR 704.3, 603.10a, 800.4a/d: a death can coincide with a loss. Leaving the
    // game alone is not dying, and only the controller still in the game may target.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task BloodArtistSeesDeathsInThePassInWhichAPlayerLoses(int arrangement, int firings)
    {
        var seat = new TestSeat();
        using var game = new TestGame(carol: seat, dave: seat);
        game.SetTurn(game.Players[3]);
        var owner = arrangement == 0 ? game.Alice : game.Bob;
        var artist = (Permanent)game.Place(owner, "Blood Artist");
        if (arrangement == 1) artist.ChangeController(game.Alice);
        var woundedOwner = arrangement == 0 ? game.Bob : game.Carol;
        var wounded = (Permanent)game.Place(woundedOwner, "Grizzly Bears");
        var unwounded = game.Place(game.Bob, "Grizzly Bears");
        Fx.DealDamage(wounded, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        var moves = game.Record<CardMovedEvent>();
        if (firings > 0) game.Script(game.Alice).QueueTargets([game.Carol]);

        await game.ResolveAsync();

        moves.Count(move => move.Card == wounded && move.ToZone == ZoneType.Graveyard).Should().Be(1);
        moves.Should().NotContain(move => move.Card == unwounded && move.ToZone == ZoneType.Graveyard);
        game.Bob.HasLost.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20 + firings);
        game.Carol.LifeTotal.Should().Be(20 - firings);
    }

    [Fact]
    public async Task TerminalLossAndDeathHappenTogetherWithoutPostgameTargeting()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Blood Artist");
        var wounded = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Fx.DealDamage(wounded, 2);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        moves.Should().ContainSingle(move => move.Card == wounded && move.ToZone == ZoneType.Graveyard);
        game.Game.Standing.Winner.Should().Be(game.Alice);
        game.Services.Stack.Count.Should().Be(0);
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 704.3, 704.5g/i/j: a doomed legend is eligible to keep, but every
    // graveyard instruction for it results in the same single departure.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task LegendChoiceAndDeathsUseOneBatch(int seats, bool keepDoomed)
    {
        var seat = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: seat, dave: seat);
        game.SetTurn(game.Bob);
        var doomed = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var healthy = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var unrelated = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        var artist = game.Place(game.Alice, "Blood Artist");
        var bee = game.Place(game.Alice, "Great Fierce Bee");
        CountersService.RemoveAll(walker, CounterType.Loyalty);
        Fx.DealDamage(doomed, 2);
        Fx.DealDamage(unrelated, 2);
        var moves = game.Record<CardMovedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueueChoice(_ => [keepDoomed ? doomed : healthy]);
        var creatureDeaths = keepDoomed ? 3 : 2;
        for (var i = 0; i < creatureDeaths; i++) game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.ResolveAsync();

        var deaths = moves.Where(move => move.ToZone == ZoneType.Graveyard).ToArray();
        deaths.Select(move => move.Card).Should().BeEquivalentTo(keepDoomed
            ? new[] { doomed, healthy, unrelated, walker }
            : new[] { doomed, unrelated, walker });
        deaths[0].Simultaneous.Should().NotBeNull();
        deaths.Should().OnlyContain(move => move.Simultaneous == deaths[0].Simultaneous);
        deaths.Single(move => move.Card == doomed).LkiController.Should().Be(game.Alice);
        deaths.Single(move => move.Card == walker).LkiHasType(CardType.Planeswalker).Should().BeTrue();
        firings.Count(e => e.Ability.Source == artist).Should().Be(creatureDeaths);
        firings.Count(e => e.Ability.Source == bee).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAndRegenerationShareTheDeathEvent(bool busShield)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        game.SetTurn(game.Bob);
        var survivor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var dying = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var original = dying.Ref;
        CountersService.Add(survivor, CounterType.PlusOnePlusOne);
        CountersService.Add(survivor, CounterType.MinusOneMinusOne);
        CountersService.Add(dying, CounterType.PlusOnePlusOne, 2);
        CountersService.Add(dying, CounterType.MinusOneMinusOne, 3);
        Fx.DealDamage(survivor, 2);
        survivor.MarkedForDestructionByDeathtouch = true;
        Fx.DealDamage(dying, 2);
        if (busShield) game.Services.Replacements.Register(new RegenerationShieldEffect(survivor));
        else survivor.AddRegenerationShield();

        var boardAtDeath = new List<(bool Tapped, int Damage, int Plus, int Minus)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == dying && move.ToZone == ZoneType.Graveyard)
                boardAtDeath.Add((survivor.IsTapped, survivor.MarkedDamage,
                    survivor.Counters.Count(CounterType.PlusOnePlusOne),
                    survivor.Counters.Count(CounterType.MinusOneMinusOne)));
        });
        var removals = game.Record<CountersRemovedEvent>();

        await game.ResolveAsync();

        boardAtDeath.Should().Equal((true, 0, 0, 0));
        survivor.Zone.Should().Be(ZoneType.Battlefield);
        survivor.MarkedForDestructionByDeathtouch.Should().BeFalse();
        survivor.RegenerationShieldCount.Should().Be(0);
        removals.Where(e => e.Target == dying).Select(e => (e.Object, e.CounterType, e.Amount, e.Remaining))
            .Should().Equal((original, CounterType.PlusOnePlusOne, 2, 0), (original, CounterType.MinusOneMinusOne, 2, 1));
        game.Game.LastKnown(original)!.Status.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Fact]
    public async Task APreventedDeathStillCancelsTheCounters()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CountersService.Add(bear, CounterType.PlusOnePlusOne);
        CountersService.Add(bear, CounterType.MinusOneMinusOne);
        Fx.DealDamage(bear, 2);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == bear && move.ToZone == ZoneType.Graveyard,
            (_, _) => null));
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Battlefield);
        bear.Counters.HasAny.Should().BeFalse();
        moves.Should().BeEmpty();
    }

    [Fact]
    public async Task ADepartingAuraAndHostKeepTheirPreEventLinks()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)await game.EnterAsync(game.Alice, "Pacifism");
        var bearRef = bear.Ref;
        var auraRef = aura.Ref;
        aura.AttachedTo.Should().BeSameAs(bear);
        bear.AddAbility(new ProtectionAbility("white"));
        Fx.DealDamage(bear, 2);

        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        game.Game.LastKnown(bearRef)!.Status.Attachments.Should().ContainSingle().Which.Should().Be(aura);
        game.Game.LastKnown(auraRef)!.Status.AttachedTo.Should().Be(bear);
    }

    // CR 603.10a, 704.3, 704.5j: both legends leave with their owner, who loses in the same check. Their controller
    // still chooses, because the one that dies decides whether the controller's own ability triggers.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASurvivorChoosesWhichOfTheLosersLegendsDies(bool counterDies)
    {
        var seat = new TestSeat();
        using var game = new TestGame(carol: seat, dave: seat);
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Alharu, Solemn Ritualist");
        var plain = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        var grown = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        foreach (var legend in new[] { plain, grown }) game.Services.Effects.Register(ControlEffects.Gain(legend, game.Alice));
        CountersService.Add(grown, CounterType.PlusOnePlusOne);
        Fx.LoseLife(game.Bob, game.Bob.LifeTotal);
        var asked = 0;
        game.Script(game.Alice).QueueChoice(_ =>
        {
            asked++;
            return [counterDies ? plain : grown];
        });

        await game.ResolveAsync();

        asked.Should().Be(1);
        game.Bob.HasLost.Should().BeTrue();
        new[] { plain, grown }.Should().OnlyContain(legend => legend.HasLeftTheGame);
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken).Should().Be(counterDies ? 1 : 0);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task CommanderReturnIsAskedOnlyForAnOwnerRemainingInTheGame(bool ownerLoses, bool terminal)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, terminal ? null : seat, format: GameFormat.Commander);
        var commander = game.CommandersOf(game.Alice).Single();
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Exile);
        var loser = ownerLoses ? game.Alice : game.Bob;
        Fx.LoseLife(loser, loser.LifeTotal);
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        loser.HasLost.Should().BeTrue();
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(ownerLoses || terminal ? 0 : 1);
        if (ownerLoses) commander.HasLeftTheGame.Should().BeTrue();
        else commander.Zone.Should().Be(terminal ? ZoneType.Exile : ZoneType.Command);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BattleProtectorIsAskedOnlyForABattleThatMayStay(bool borrowed, bool terminal)
    {
        using var game = new TestGame(carol: new TestSeat());
        var owner = borrowed ? game.Bob : game.Alice;
        game.Script(owner).QueueChoice(_ => [borrowed ? game.Alice : game.Bob]);
        var battle = (Permanent)await game.EnterAsync(owner, "Invasion of Gobakhan");
        if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(battle, game.Alice));
        battle.BattleProtectorId = game.Alice.Id;
        Fx.LoseLife(game.Alice, game.Alice.LifeTotal);
        if (terminal) Fx.LoseLife(game.Carol, game.Carol.LifeTotal);
        var asked = 0;
        var alreadyLost = false;
        game.Script(game.Alice).QueueChoice(_ =>
        {
            asked++;
            alreadyLost = game.Alice.HasLost;
            return [game.Carol];
        });

        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        asked.Should().Be(borrowed && !terminal ? 1 : 0);
        if (!borrowed) battle.HasLeftTheGame.Should().BeTrue();
        else if (terminal) battle.BattleProtectorId.Should().Be(game.Alice.Id);
        else
        {
            alreadyLost.Should().BeFalse();
            battle.Controller.Should().BeSameAs(owner);
            battle.Zone.Should().Be(ZoneType.Battlefield);
            battle.BattleProtectorId.Should().Be(game.Carol.Id);
        }
    }

    // CR 104.4a, 704.3, 704.5a–c, 704.6c: all causes belong to the same loss event.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task LossesFromDifferentChecksShareOneStanding(int seats, bool allLeave)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, format: GameFormat.Commander, dave: extra);
        game.SetTurn(game.Bob);
        var commander = game.Alice.Zones.Command.CardsView.Single();
        Fx.LoseLife(game.Alice, game.Alice.LifeTotal);
        game.Game.Commanders.NoteCombatDamage(commander, game.Alice, 21);
        game.Game.Commanders.NoteCombatDamage(commander, game.Bob, 21);
        if (seats == 4 && allLeave)
        {
            game.Carol.AddPoisonCounters(10);
            game.Players[3].MarkTriedToDrawFromEmptyLibrary();
        }

        await game.ResolveAsync();

        game.Game.Departures.Should().HaveCount(allLeave ? seats : 2)
            .And.OnlyContain(departure => departure.Order == 1 && departure.Reason == LeaveReason.Lost);
        game.Game.Standing.Winner.Should().BeNull();
        game.Game.Standing.Rows.Where(row => row.Player.HasLost).Should()
            .OnlyContain(row => row.Place == (allLeave ? 1 : 3));
    }
}
