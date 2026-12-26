using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class SarkhanDragonAscendantInAGameTests
{
    private const string Sarkhan = "Sarkhan, Dragon Ascendant";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Validates(Sarkhan, 1)]
    public async Task CastingSarkhanCanBeholdOneDragonFromEitherZone(bool revealHand)
    {
        using var game = new TestGame(carol: new());
        var sarkhan = (Permanent)game.Place(game.Alice, Sarkhan, ZoneType.Hand);
        var dragon = game.Place(game.Alice, "Shivan Dragon");
        var hand = game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        var hidden = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Bob, "Stormbreath Dragon");
        var reveals = game.Record<CardRevealedEvent>();
        game.AddMana(game.Alice, "2");
        (await game.CastAsync(game.Alice, sarkhan)).Should().BeFalse();
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo([dragon, hand]);
            HandReveals.IsVisibleTo(hand, game.Carol).Should().BeFalse();
            return [revealHand ? hand : dragon];
        });
        var visibleDuringReveal = false;
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ =>
        {
            visibleDuringReveal = HandReveals.IsVisibleTo(hand, game.Carol);
            HandReveals.IsVisibleTo(hidden, game.Carol).Should().BeFalse();
        });

        (await game.CastAsync(game.Alice, sarkhan)).Should().BeTrue();
        await game.ResolveAsync();

        sarkhan.Zone.Should().Be(ZoneType.Battlefield);
        CurrentCharacteristics.Types(sarkhan).Should().Equal(CardType.Creature);
        sarkhan.GetEffectiveSupertypes().Should().ContainSingle().Which.Should().Be(CardSupertype.Legendary);
        sarkhan.GetEffectiveColors().Should().Equal(ManaColor.Red);
        sarkhan.ManaCost.Should().Be("{1}{R}");
        Characteristics(sarkhan, power: 2, dragon: false);
        hand.Zone.Should().Be(ZoneType.Hand);
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        reveals.Select(e => e.Card).Should().Equal(revealHand ? [hand] : []);
        visibleDuringReveal.Should().Be(revealHand);
        HandReveals.IsVisibleTo(hand, game.Carol).Should().BeFalse();
        Treasures(game.Alice).Should().ContainSingle().Which.IsTapped.Should().BeFalse();
        Treasures(game.Bob).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeclineAndNoEligibleDragonBothLeaveTheTreasureUncreated(bool canBehold)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Shivan Dragon");
        if (canBehold) game.Place(game.Alice, "Glorybringer", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(false);
        var offers = 0;
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is Majik.Core.Decisions.YesNo { Offer: not null }) offers++;
        };
        var reveals = game.Record<CardRevealedEvent>();

        game.Enter(game.Alice, Sarkhan);
        await game.ResolveAsync();

        offers.Should().Be(canBehold ? 1 : 0);
        reveals.Should().BeEmpty();
        Treasures(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task TheEntryAbilityResolvesAfterSarkhanReturnsToHandAndLosesHisDragonSubtype()
    {
        using var game = new TestGame();
        var sarkhan = (Permanent)game.Place(game.Alice, Sarkhan);
        var other = game.Place(game.Alice, "Shivan Dragon");
        game.Enter(game.Alice, "Glorybringer");
        await game.ResolveAsync();
        Characteristics(sarkhan, power: 3, dragon: true);

        // CR 400.7, 701.4: the returned card in hand has its printed Human Druid subtypes.
        var reveals = game.Record<CardRevealedEvent>();
        game.Leave(sarkhan, ZoneType.Hand);
        game.Services.Zones.MoveCard(sarkhan, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        var firingObject = sarkhan.Ref;
        game.Leave(sarkhan, ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().NotContain(sarkhan);
            return [other];
        });
        await game.ResolveAsync();

        sarkhan.Ref.Should().NotBe(firingObject);
        CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Dragon).Should().BeFalse();
        reveals.Should().BeEmpty();
        Treasures(game.Alice).Should().ContainSingle();
    }

    [Fact]
    public async Task TheEntryFiringKeepsItsControllerAndTreasureUsesTokenReplacement()
    {
        using var game = new TestGame(carol: new());
        var chosen = game.Place(game.Alice, "Nameless Inversion", ZoneType.Hand);
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Bob, "Shivan Dragon");
        var sarkhan = (Permanent)game.Enter(game.Alice, Sarkhan);
        game.Services.Effects.Register(ControlEffects.Gain(sarkhan, game.Bob));
        game.Script(game.Alice).QueueYesNo(true);
        var reveals = game.Record<CardRevealedEvent>();

        await game.ResolveAsync();

        sarkhan.Controller.Should().Be(game.Bob);
        reveals.Should().ContainSingle(e => ReferenceEquals(e.Card, chosen));
        Treasures(game.Alice).Should().HaveCount(2);
        Treasures(game.Bob).Should().BeEmpty();
    }

    [Fact]
    [Validates(Sarkhan, 2)]
    public async Task EachSimultaneousDragonEntryAddsACounterAndTemporaryCharacteristics()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, "Mountain", ZoneType.Library);
        var sarkhan = (Permanent)game.Place(game.Alice, Sarkhan);
        game.Enter(game.Bob, "Shivan Dragon");
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Characteristics(sarkhan, power: 2, dragon: false);

        var dragon = (Permanent)game.Place(game.Carol, "Dragon Egg");
        IReadOnlyList<Permanent> entrants;
        using (game.Game.EnterScope())
            entrants = TokenFactory.CreateCopies(dragon, game.Alice, 2, game.Services.Zones);
        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        firings.Select(f => f.TriggeringObject!.Object).Should().Equal(entrants.Select(e => e.Ref));
        game.Services.Effects.Register(ControlEffects.Gain(sarkhan, game.Bob));
        game.Leave(entrants[0], ZoneType.Exile);

        await game.ResolveAsync();

        sarkhan.Controller.Should().Be(game.Bob);
        Characteristics(sarkhan, power: 4, dragon: true);
        var fork = SandboxGame.From(game.Players, new GameRandom(5),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkedBob = fork.State.PlayerFor(game.Bob);
        using (fork.Driver.Open())
        {
            var forked = forkedBob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.InstanceId == sarkhan.InstanceId);
            Characteristics(forked, power: 4, dragon: true);
            await fork.Driver.RunTurnAsync(forkedBob, 2);
            Characteristics(forked, power: 4, dragon: false);
        }
        Characteristics(sarkhan, power: 4, dragon: true);
        await game.RunTurnAsync(game.Bob);
        Characteristics(sarkhan, power: 4, dragon: false);
    }

    [Theory]
    [InlineData("Hardened Scales", 4)]
    [InlineData("Solemnity", 2)]
    public async Task TheTemporaryEffectsResolveEvenWhenTheCounterPlacementIsReplaced(string replacement, int power)
    {
        using var game = new TestGame();
        var sarkhan = (Permanent)game.Place(game.Alice, Sarkhan);
        game.Place(game.Alice, replacement);
        game.Enter(game.Alice, "Shivan Dragon");
        await game.ResolveAsync();
        Characteristics(sarkhan, power, dragon: true);
    }

    [Fact]
    public async Task AWaitingDragonFiringCannotChangeAReturnedIncarnation()
    {
        using var game = new TestGame();
        var sarkhan = (Permanent)game.Place(game.Alice, Sarkhan);
        game.Enter(game.Alice, "Shivan Dragon");
        var original = sarkhan.Ref;
        game.Leave(sarkhan, ZoneType.Exile);
        game.Services.Zones.MoveCard(sarkhan, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        sarkhan.Ref.Should().NotBe(original);

        await game.ResolveAsync();
        Characteristics(sarkhan, power: 2, dragon: false);

        game.Enter(game.Alice, "Glorybringer");
        game.Enter(game.Bob, "Stormbreath Dragon");
        await game.ResolveAsync();
        Characteristics(sarkhan, power: 3, dragon: true);
    }

    [Fact]
    public async Task ADragonSarkhanCanTriggerOnHisOwnEntry()
    {
        using var game = new TestGame();
        var anchor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(anchor, ObjectFilter.Is(CardSubtype.Human), CardSubtype.Dragon));
        game.Script(game.Alice).QueueYesNo(false);
        var sarkhan = (Permanent)game.Enter(game.Alice, Sarkhan);

        await game.ResolveAsync();

        Characteristics(sarkhan, power: 3, dragon: true);
        Treasures(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public async Task AFacadeReplayRecreatesTheTreasureAndTemporaryDragonFromTheLoggedChoices()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(348944974));
            var table = LiveTable.Create(new Seat(
                Hand: [Sarkhan, "Glorybringer", "Shivan Dragon", "Universal Automaton"],
                Battlefield: ["Mountain", "Mountain", "Mountain"]), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var live = Position();
        using var facade = live.Facade;
        var sarkhan = (Permanent)live.In(live.Alice, ZoneType.Hand, Sarkhan);
        var handDragon = live.In(live.Alice, ZoneType.Hand, "Glorybringer");
        var entrant = live.In(live.Alice, ZoneType.Hand, "Universal Automaton");
        live.ChoiceAnswer = prompt => prompt.Label?.Contains("behold a Dragon", StringComparison.Ordinal) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [handDragon.InstanceId])
            : null;
        GameSnapshot? save = null;
        live.Observe = prompt =>
        {
            if (save is null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && live.StackCount == 0
                && CurrentCharacteristics.HasSubtype(sarkhan, CardSubtype.Dragon))
            {
                Characteristics(sarkhan, power: 3, dragon: true);
                Treasures(live.Alice).Should().ContainSingle();
                save = facade.SaveSnapshot();
            }
        };

        await live.RunAsync(live.InMain(() => LiveTable.Cast(sarkhan), () => LiveTable.Cast(entrant)));
        live.Problems.Should().BeEmpty();
        Characteristics(sarkhan, power: 3, dragon: false);
        save.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var restored = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.InstanceId == sarkhan.InstanceId);
        Characteristics(restored, power: 3, dragon: true);
        Treasures(replay.Alice).Should().ContainSingle();
        var restoredHandDragon = replay.Alice.Zones.Hand.GetCards().OfType<Card>().Single(c => c.InstanceId == handDragon.InstanceId);
        HandReveals.IsVisibleTo(restoredHandDragon, replay.Seats[2]).Should().BeFalse();
    }

    [Theory]
    [InlineData("Champions of the Perfect")]
    [InlineData("Dispelling Exhale")]
    [InlineData("Molten Exhale")]
    [InlineData("Celestial Reunion")]
    [InlineData("Theorist's Sanctum")]
    public void OtherBeholdVariantsRemainRefused(string name) => CardImplementation.RefusalOf(name).Should().NotBeNull();

    private static IEnumerable<Permanent> Treasures(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsToken && c.Name == "Treasure Token");

    private static void Characteristics(Permanent sarkhan, int power, bool dragon)
    {
        sarkhan.GetEffectiveSubtypes().Should().BeEquivalentTo(dragon
            ? [CardSubtype.Human, CardSubtype.Druid, CardSubtype.Dragon]
            : new[] { CardSubtype.Human, CardSubtype.Druid });
        CombatAbilities.HasKeyword(sarkhan, "Flying").Should().Be(dragon);
        sarkhan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(power - 2);
        (sarkhan.GetEffectivePower(), sarkhan.GetEffectiveToughness()).Should().Be((power, power));
    }
}
