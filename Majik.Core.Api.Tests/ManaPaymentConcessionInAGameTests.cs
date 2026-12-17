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
        bus.Register(new ReplaceColoredMana(game.Alice, ManaColor.Blue));
        bus.Register(new ReplaceColoredMana(game.Alice, ManaColor.Red));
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

    // CR 605.3a — which of two abilities that make the same mana (the Caves' or Urborg's {B}).
    [Fact]
    public async Task ConcedingAtTheChoiceOfManaAbility_ActivatesNeither()
    {
        var table = Table(3, new Seat(), new Seat(Battlefield: [Caves, "Chromatic Lantern"]));
        using var facade = table.Facade;
        var land = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Caves);
        foreach (var name in new[] { Caves, "Chromatic Lantern" })
            facade.Game.Services.Effects.Register(ControlEffects.Gain(
                (Permanent)table.In(table.Bob, ZoneType.Battlefield, name), table.Alice));

        var departure = await ConcedeAtAsync(table,
            prompt => !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && !prompt.ExpectedKinds.Contains(nameof(MulliganCommand)),
            () => new ActivateManaAbilityCommand(land.InstanceId, "B"));

        await AssertLeftAsync(table, departure, 3);
        land.IsTapped.Should().BeFalse();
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
        if (seats == 3)
        {
            table.Carol.HasLost.Should().BeFalse();
            table.Prompts.Should().Contain(p => p.PlayerId != table.Alice.Id, "the others play on");
        }
    }
}
