using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 104.3a, 605.3b, 800.4a — a player who concedes while a mana ability of theirs is asking them
/// something leaves the game at once: nothing more of that activation or of the payment it was part of
/// happens to them, and the other players play on (majik#6499).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ManaPaymentConcessionInAGameTests
{
    private const string Caves = "Caves of Koilos";
    private const string Brass = "City of Brass";

    // CR 400.7, 616.1, 800.4a. Reverting control does not make a new object. A surviving
    // permanent still takes the damage, and an ordinary move is not its controller's sacrifice.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DamageAndOrdinaryMovesFollowTheObjectWhenItsControllerLeaves(bool damage)
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var land = (Permanent)game.Place(game.Carol, Caves);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Alice));
        var bus = game.Services.Replacements;
        bus.OrderChooser = (player, _) =>
        {
            game.Game.Leave(player, LeaveReason.Conceded);
            return 0;
        };
        if (damage)
        {
            var shield = new PreventNextNDamageToAnyTargetShield(1, land);
            bus.Register(shield);
            bus.Register(new LambdaReplacement<DamageIntent>((_, _) => true,
                (intent, _) => intent with { Amount = intent.Amount * 2 }));
            var result = bus.Apply(new DamageIntent(land, 2, TargetCreature: bear));
            result!.TargetCreature.Should().BeSameAs(bear);
            result.Amount.Should().Be(2);
            shield.RemainingPool.Should().Be(0);
        }
        else
        {
            foreach (var zone in new[] { ZoneType.Hand, ZoneType.Exile })
                bus.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.Card == bear && intent.ToZone == ZoneType.Graveyard,
                    (intent, _) => intent with { ToZone = zone }));
            var result = bus.Apply(new ZoneMoveIntent(bear, ZoneType.Battlefield, ZoneType.Graveyard));
            result!.Card.Should().BeSameAs(bear);
            result.ToZone.Should().BeOneOf(ZoneType.Hand, ZoneType.Exile);
        }
        game.Alice.HasLost.Should().BeTrue();
        bear.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    public void APlayerLeavingAtTheLifeGainQuestionGainsNothing()
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var bus = game.Services.Replacements;
        foreach (var change in new Func<int, int>[] { n => n + 1, n => n * 2 })
            bus.Register(new LambdaReplacement<LifeGainIntent>((_, _) => true,
                (intent, _) => intent with { Amount = change(intent.Amount) }, oneShot: true));
        bus.OrderChooser = (player, _) =>
        {
            game.Game.Leave(player, LeaveReason.Conceded);
            return 0;
        };
        game.Alice.GainLife(1);
        game.Alice.HasLost.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(20);
        bus.Registered<LifeGainIntent>().Should().HaveCount(2);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ADepartureDuringAnObjectCost_RechecksTheSourceBeforePaying(bool discard, bool ownerLeaves)
    {
        var name = discard ? "Wastes" : "Phyrexian Tower";
        var table = Table(3, new Seat(Hand: ["Opt", "Shock"], Battlefield: ["Grizzly Bears", "Savannah Lions"]),
            new Seat(Battlefield: [name]));
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Bob, ZoneType.Battlefield, name);
        if (discard)
            source.AddAbility(new ManaAbility(source, table.Bob, ManaCost.Parse("B"), null,
                ManaAbilityCosts.Pays(new Costs.DiscardACardCost())));
        facade.Game.Services.Effects.Register(ControlEffects.Gain(source, table.Alice));
        var made = new List<ManaAbilityActivatedEvent>();
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(made.Add);
        Task? departure = null;
        var offers = 0;
        table.CancelPrompt = prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || prompt.ChoiceView is null || ++offers != 1) return false;
            departure = facade.ConcedeAsync(ownerLeaves ? table.Bob.Id : table.Carol.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => new ActivateManaAbilityCommand(source.InstanceId, "B")));

        table.Problems.Should().BeEmpty();
        await departure!.WaitAsync(HangGuard.Bound);
        offers.Should().Be(ownerLeaves ? 1 : 2);
        source.HasLeftTheGame.Should().Be(ownerLeaves);
        made.Should().HaveCount(ownerLeaves ? 0 : 1);
        table.Alice.Zones.Graveyard.GetCards().Should().HaveCount(ownerLeaves ? 0 : 1);
    }

    // CR 113.7a, 605.3b, 800.4a. Once the cost is paid, losing the source and losing the
    // recipient are different. Queue the departure between payment and production, with no
    // question to take it up first, and require replay to consume the very same marker.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADepartureDuringTheCost_ReplaysAtTheManaCheckpoint(bool payerLeaves)
    {
        static LiveTable Position()
        {
            var t = Table(3, new Seat(), new Seat(Battlefield: ["Mana Confluence"]));
            t.KeepOpeningHands = true;
            var source = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Mana Confluence");
            t.Facade.Game.Services.Effects.Register(ControlEffects.Gain(source, t.Alice));
            return t;
        }

        var table = Position();
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mana Confluence");
        var departing = payerLeaves ? table.Alice : table.Bob;
        Task? departure = null;
        facade.EventBus.Subscribe<LifePaidEvent>(_ => departure ??= facade.ConcedeAsync(departing.Id));
        GameSnapshot? saved = null;
        table.Observe = _ =>
        {
            if (departing.HasLost) saved ??= facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => new ActivateManaAbilityCommand(land.InstanceId, "W")));
        table.Problems.Should().BeEmpty();
        await departure!.WaitAsync(HangGuard.Bound);
        saved.Should().NotBeNull();
        var marker = saved!.Log.Select(a => a.Command).OfType<LoggedDeparture>().Single();
        marker.Input.Point.Boundary.Should().Be(DepartureBoundary.Mana);
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Log.Actions.Select(a => a.Command).OfType<LoggedDeparture>().Should().Equal(marker);
        replay.Alice.ManaPool.White.Should().Be(payerLeaves ? 0 : 1);
        replay.Game.Departures.Single().Player.Name.Should().Be(departing.Name);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public async Task ConcedingWhileOrderingLifeLoss_DoesNotPayLifeOrUseAReplacement(int seats, bool casting)
    {
        var table = Table(seats, new Seat(Hand: ["Savannah Lions"], Battlefield: ["Mana Confluence"]), new Seat());
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Battlefield, "Mana Confluence");
        var lions = table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        foreach (var change in new Func<int, int>[] { n => n + 1, n => n * 2 })
            facade.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
                (intent, _) => intent.Target == table.Alice,
                (intent, _) => intent with { Amount = change(intent.Amount) }, oneShot: true));
        var paid = new List<LifePaidEvent>();
        facade.EventBus.Subscribe<LifePaidEvent>(paid.Add);
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);

        var departure = await ConcedeAtAsync(table, p => p.ModeOptions?.Count == 2,
            () => casting ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W"));

        await AssertLeftAsync(table, departure, seats);
        table.Alice.LifeTotal.Should().Be(20);
        paid.Should().BeEmpty();
        facade.Replacements.Registered<LifeLossIntent>().Should().HaveCount(2);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AFailureDuringManaProductionIsNotAnIllegalAction(bool casting, bool duringReplacement)
    {
        var table = Table(3, new Seat(Hand: ["Savannah Lions"], Battlefield: [Caves]),
            new Seat(Battlefield: ["Furnace of Rath"]));
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Battlefield, Caves);
        var lions = table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);
        if (duringReplacement) facade.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        await table.RunAsync(table.InMain(() =>
        {
            if (duringReplacement)
                facade.Replacements.OrderChooser = (_, _) => throw new InvalidOperationException("Order failed");
            else
                facade.Game.ReplayDeparture = (point, _) => point.Boundary == DepartureBoundary.Mana
                    ? throw new InvalidOperationException("Invalid departure marker") : 0;
            return casting ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W");
        }));

        table.Problems.Should().Contain(duringReplacement
            ? "game faulted: Order failed" : "game faulted: Invalid departure marker");
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public async Task ConcedingAtTheDamageChoice_ReturnsTheBorrowedLandAndRemovesTheDepartingPlayersSpell(int seats, bool casting)
    {
        var table = Table(seats, new Seat(Hand: ["Savannah Lions"]), new Seat(Battlefield: [Caves, "Furnace of Rath"]));
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Caves);
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        facade.Game.Services.Effects.Register(ControlEffects.Gain(land, table.Alice));
        var shield = new PreventNextNDamageToAnyTargetShield(1);
        facade.Replacements.Register(shield);
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 2,
            () => casting ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W"));

        await AssertLeftAsync(table, departure, seats);
        shield.RemainingPool.Should().Be(1, "the abandoned choice consumes nothing (CR 614.5)");
        lions.Zone.Should().NotBe(ZoneType.Battlefield);
        facade.LiveStack.Count.Should().Be(0);
        if (seats == 3)
        {
            lions.HasLeftTheGame.Should().BeTrue();
            land.Zone.Should().Be(ZoneType.Battlefield);
            land.Controller.Should().BeSameAs(table.Bob);
        }
    }

    // The departure is taken up inside the payment; a saved game has to take it up there again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASaveMadeAfterwards_ReplaysTheConcessionAtTheDamageChoice(bool casting)
    {
        static LiveTable Position()
        {
            var position = Table(3, new Seat(Hand: ["Savannah Lions"]), new Seat(Battlefield: [Caves, "Furnace of Rath"]));
            position.Facade.Game.Services.Effects.Register(ControlEffects.Gain(
                (Permanent)position.In(position.Bob, ZoneType.Battlefield, Caves), position.Alice));
            position.Facade.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
            position.KeepOpeningHands = true;
            return position;
        }

        var table = Position();
        using var facade = table.Facade;
        var land = table.In(table.Alice, ZoneType.Battlefield, Caves); // under her control already
        var lions = table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);
        GameSnapshot? saved = null;

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 2,
            () => casting ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W"),
            observe: prompt =>
            {
                if (prompt.PlayerId != table.Alice.Id && table.Alice.HasLost) saved ??= facade.SaveSnapshot();
            });

        await departure.WaitAsync(HangGuard.Bound);
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        replay.Game.Departures.Select(left => (left.Player.Name, left.Reason))
            .Should().Equal(facade.Game.Departures.Select(left => (left.Player.Name, left.Reason)));
        replay.Game.Players[0].ManaPool.IsEmpty.Should().BeTrue();
        replay.LiveStack.Count.Should().Be(0);
    }

    // CR 104.3a — "immediately" also when the question in front of the activation is another player's:
    // the payer has left before any mana would be added to them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcedingWhileAnotherPlayerOrdersTheRedirectedDamage_AddsNoMana(bool casting)
    {
        var table = Table(3, new Seat(Hand: ["Savannah Lions"], Battlefield: [Caves]), new Seat());
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Caves);
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        facade.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, table.Alice),
            (intent, _) => intent with { TargetPlayer = table.Bob }));
        // One more and twice as much: the order matters, so Bob is asked (CR 616.1).
        foreach (var change in new Func<int, int>[] { amount => amount + 1, amount => amount * 2 })
            facade.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => ReferenceEquals(intent.TargetPlayer, table.Bob),
                (intent, _) => intent with { Amount = change(intent.Amount) }));
        var produced = new List<ManaAbilityActivatedEvent>();
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(produced.Add);
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);
        Task? departure = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Bob.Id && prompt.ModeOptions?.Count == 2)
                departure ??= facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => departure is not null && prompt.PlayerId == table.Alice.Id;

        await table.RunAsync(table.InMain(() => casting
            ? LiveTable.Cast(lions) : new ActivateManaAbilityCommand(land.InstanceId, "W")));

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull("the question was asked: {0}", Asked(table));
        await AssertLeftAsync(table, departure!, 3);
        produced.Should().BeEmpty();
        facade.LiveStack.Count.Should().Be(0);
    }

    // CR 800.4a — the activation reports that no mana was made instead of failing, and a player who has
    // left is asked nothing further.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnActivationWhosePlayerLeavesAtAQuestion_MakesNothing_AndAsksNothingMore(bool damage)
    {
        using var game = new TestGame(carol: new());
        var land = (Permanent)game.Place(game.Alice, Caves);
        var bus = game.Services.Replacements;
        if (damage)
        {
            game.Place(game.Bob, "Furnace of Rath");
            bus.Register(new PreventNextNDamageToAnyTargetShield(1));
        }
        bus.Register(new ReplaceColoredMana(game.Alice, ManaColor.Blue));
        bus.Register(new ReplaceColoredMana(game.Alice, ManaColor.Red));
        var questions = 0;
        using var scope = game.Game.EnterScope();
        bus.OrderChooser = (player, _) =>
        {
            questions++;
            game.Game.Leave(player, LeaveReason.Conceded);
            return 0;
        };
        var white = land.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse("W"));

        var made = await new ManaAbilityActivator(game.Services.EventBus)
            .ActivateManaAbilityAsync(white, game.Alice, game.Context(game.Alice));

        made.Should().BeNull();
        questions.Should().Be(1);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 800.4a — the same for mana an awaited instruction of a definition adds (no land involved).
    [Fact]
    public async Task AnAwaitedAdditionWhosePlayerLeavesAtTheQuestion_AddsNothing()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Caves);
        var bus = game.Services.Replacements;
        foreach (var color in new[] { "U", "R" })
            bus.Register(new LambdaReplacement<ManaAddition>((_, _) => true,
                (intent, _) => intent with { Mana = ManaCost.Parse(color) }, oneShot: true));
        using var scope = game.Game.EnterScope();
        bus.OrderChooser = (player, _) =>
        {
            game.Game.Leave(player, LeaveReason.Conceded);
            return 0;
        };

        await game.Alice.AddManaToPoolAsync(ManaCost.Parse("W"), source.Ref, ManaDuration.Step,
            ResolutionContext.For(game.Alice, agent: null, game.Context(game.Alice), chosenTargets: null));

        game.Alice.HasLost.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        bus.Registered<ManaAddition>().Should().HaveCount(2);
    }

    // CR 605.3a, 601.2h — the choice of what to sacrifice for the mana.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcedingAtTheSacrificeChoice_SacrificesNothing(bool casting)
    {
        var table = Table(3, new Seat(Hand: ["Gifted Aetherborn"]),
            new Seat(Battlefield: ["Phyrexian Tower", "Savannah Lions", "Grizzly Bears"]));
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Phyrexian Tower");
        var creatures = new[] { "Savannah Lions", "Grizzly Bears" }
            .Select(n => (Permanent)table.In(table.Bob, ZoneType.Battlefield, n)).ToArray();
        foreach (var p in creatures.Append(land))
            facade.Game.Services.Effects.Register(ControlEffects.Gain(p, table.Alice));
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, "Gifted Aetherborn");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.Candidates?.Any(c => c.InstanceId == creatures[0].InstanceId) == true,
            () => casting ? LiveTable.Cast(spell) : new ActivateManaAbilityCommand(land.InstanceId, "B"));

        await AssertLeftAsync(table, departure, 3);
        spell.HasLeftTheGame.Should().BeTrue();
        facade.LiveStack.Count.Should().Be(0);
        foreach (var p in creatures.Append(land))
        {
            p.Zone.Should().Be(ZoneType.Battlefield);
            p.Controller.Should().BeSameAs(table.Bob);
        }
    }

    // CR 605.1b, 605.4a — the choice a triggered mana ability asks for. A payment plans this choice
    // itself, so it is asked when the ability is activated at priority.
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task ConcedingAtATriggeredManaChoice_AddsNothingToTheDepartingPlayer(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Savannah Lions"], Battlefield: ["Fertile Ground"]),
            new Seat(Battlefield: ["Plains"]));
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Plains");
        var aura = (Enchantment)table.In(table.Alice, ZoneType.Battlefield, "Fertile Ground");
        aura.AttachTo(land);
        facade.Game.Services.Effects.Register(ControlEffects.Gain(land, table.Alice));
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 5,
            () => new ActivateManaAbilityCommand(land.InstanceId, "W"));

        await AssertLeftAsync(table, departure, seats, pool: seats == 2 ? 1 : 0); // {W} came before the choice
        lions.Zone.Should().NotBe(ZoneType.Battlefield);
        facade.LiveStack.Count.Should().Be(0);
    }

    // CR 616.1, 106.4 — the order of the replacements of the mana itself.
    // A payment plans this order itself, so it is asked when the ability is activated at priority.
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task ConcedingAtTheManaReplacementChoice_AddsNoMana(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Savannah Lions"], Battlefield: ["Plains"]), new Seat());
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Plains");
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        facade.Replacements.Register(new ReplaceColoredMana(table.Alice, ManaColor.Blue));
        facade.Replacements.Register(new ReplaceColoredMana(table.Alice, ManaColor.Red));

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 2,
            () => new ActivateManaAbilityCommand(land.InstanceId, "W"));

        await AssertLeftAsync(table, departure, seats);
        lions.Zone.Should().NotBe(ZoneType.Battlefield);
        facade.LiveStack.Count.Should().Be(0);
    }

    // CR 616.1 — the same choice for mana a resolving spell adds (Dark Ritual).
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task ConcedingAtTheReplacementChoiceOfARitual_AddsNoMana(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Dark Ritual"], Battlefield: ["Swamp"]), new Seat());
        using var facade = table.Facade;
        var ritual = (Card)table.In(table.Alice, ZoneType.Hand, "Dark Ritual");
        facade.Replacements.Register(new ReplaceColoredMana(table.Alice, ManaColor.Blue));
        facade.Replacements.Register(new ReplaceColoredMana(table.Alice, ManaColor.Red));
        // The land's own mana is replaced first; the ritual's is the second question.
        var asked = 0;
        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 2 && ritual.Zone == ZoneType.Stack && ++asked > 0,
            () => LiveTable.Cast(ritual));

        await AssertLeftAsync(table, departure, seats);
        facade.LiveStack.Count.Should().Be(0);
    }

    // CR 614.5, 701.21a, 800.4a — two replacements of where the sacrificed creature goes: the
    // player who left cannot sacrifice the creature that has returned to its owner.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcedingAtTheReplacementChoiceOfASacrificeCost_MovesNothing(bool casting)
    {
        var table = Table(3, new Seat(Hand: ["Gifted Aetherborn"]),
            new Seat(Battlefield: ["Phyrexian Tower", "Savannah Lions"]));
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Phyrexian Tower");
        var creature = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Savannah Lions");
        foreach (var p in new[] { land, creature })
            facade.Game.Services.Effects.Register(ControlEffects.Gain(p, table.Alice));
        foreach (var zone in new[] { ZoneType.Exile, ZoneType.Hand })
            facade.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => ReferenceEquals(intent.Card, creature) && intent.ToZone == ZoneType.Graveyard,
                (intent, _) => intent with { ToZone = zone }));
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, "Gifted Aetherborn");
        table.ManaAnswer = _ => new ChooseManaCommand([land.InstanceId]);

        var departure = await ConcedeAtAsync(table,
            prompt => prompt.ModeOptions?.Count == 2,
            () => casting ? LiveTable.Cast(spell) : new ActivateManaAbilityCommand(land.InstanceId, "B"));

        await AssertLeftAsync(table, departure, 3);
        spell.HasLeftTheGame.Should().BeTrue();
        facade.LiveStack.Count.Should().Be(0);
        creature.Zone.Should().Be(ZoneType.Battlefield);
        creature.Controller.Should().BeSameAs(table.Bob);
    }

    // CR 605.3a, 602.2b — paying while something resolves ("unless you pay"), not while casting.
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task ConcedingAtTheDamageChoiceOfAPaymentDuringResolution_PlaysOn(int seats)
    {
        var table = Table(seats, new Seat(Hand: ["Savannah Lions"], Battlefield: ["Plains", Brass, Brass, Brass]),
            new Seat(Hand: ["Mana Leak"], Battlefield: ["Island", "Island", "Furnace of Rath"]));
        using var facade = table.Facade;
        var plains = table.In(table.Alice, ZoneType.Battlefield, "Plains");
        var lions = (Card)table.In(table.Alice, ZoneType.Hand, "Savannah Lions");
        var leak = (Card)table.In(table.Bob, ZoneType.Hand, "Mana Leak");
        facade.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        // City of Brass only makes mana by damaging its controller, so the Leak's {3} asks about it.
        var brass = table.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == Brass).Select(c => c.InstanceId).ToArray();
        table.ManaAnswer = prompt => prompt.PlayerId != table.Alice.Id ? null
            : new ChooseManaCommand(leak.Zone == ZoneType.Hand ? [plains.InstanceId] : brass);
        Task? departure = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && prompt.ModeOptions?.Count == 2)
                departure ??= facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => departure is not null && prompt.PlayerId == table.Alice.Id;

        await table.RunAsync(
            table.InMain(() => LiveTable.Cast(lions)),
            _ => leak.Zone == ZoneType.Hand && lions.Zone == ZoneType.Stack ? LiveTable.Cast(leak) : null);

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull("the question was asked: {0}", Asked(table));
        await AssertLeftAsync(table, departure!, seats);
        if (seats == 3) facade.LiveStack.Count.Should().Be(0); // the two-player game is over
    }

    // CR 605.3a — which of two abilities that make {B}, the Caves' own or the one from Chromatic Lantern.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ConcedingAtTheChoiceOfManaAbility_ActivatesNeither(int seats)
    {
        var owner = new Seat(Battlefield: [Caves, "Chromatic Lantern"]);
        var table = seats == 3 ? Table(seats, new Seat(), owner) : LiveTable.Create(new Seat(), owner, new Seat(), new Seat());
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Caves);
        foreach (var name in new[] { Caves, "Chromatic Lantern" })
            facade.Game.Services.Effects.Register(ControlEffects.Gain(
                (Permanent)table.In(table.Bob, ZoneType.Battlefield, name), table.Alice));

        var departure = await ConcedeAtAsync(table,
            prompt => !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && !prompt.ExpectedKinds.Contains(nameof(MulliganCommand)),
            () => new ActivateManaAbilityCommand(land.InstanceId, "B"));

        await AssertLeftAsync(table, departure, seats);
        land.IsTapped.Should().BeFalse();
        land.Controller.Should().BeSameAs(table.Bob);
        table.Prompts[^1].PlayerId.Should().NotBe(table.Alice.Id);
    }

    private static string Asked(LiveTable table) => string.Join(" | ", table.Prompts.Select(p =>
        $"{string.Join('/', p.ExpectedKinds)}:{p.ModeOptions?.Count}:{p.Label}"));

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat());

    private static async Task<Task> ConcedeAtAsync(LiveTable table, Func<PromptDto, bool> asked, Func<GameCommand> act,
        Action<PromptDto>? observe = null)
    {
        Task? departure = null;
        table.Observe = prompt =>
        {
            observe?.Invoke(prompt);
            if (prompt.PlayerId == table.Alice.Id && asked(prompt))
                departure ??= table.Facade.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => departure is not null && prompt.PlayerId == table.Alice.Id;

        await table.RunAsync(table.InMain(act));

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull("the question was asked: {0}", Asked(table));
        return departure!;
    }

    private static async Task AssertLeftAsync(LiveTable table, Task departure, int seats, int pool = 0)
    {
        await departure.WaitAsync(HangGuard.Bound);
        table.Alice.HasLost.Should().BeTrue();
        table.Alice.ManaPool.Total.Should().Be(pool);
        table.Facade.RemoteAgentOf(table.Alice.Id).HasPending.Should().BeFalse();
        table.Bob.HasLost.Should().BeFalse();
        if (seats == 2) (await table.Facade.FullGameTask!).Winner.Should().BeSameAs(table.Bob);
        if (seats == 3)
        {
            table.Carol.HasLost.Should().BeFalse();
            table.Prompts[^1].PlayerId.Should().NotBe(table.Alice.Id, "a survivor gets a new prompt after the concession");
        }
    }
}
