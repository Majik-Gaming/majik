using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6519 — the cards whose "[Own name] enters tapped." line is read by the <c>enters-tapped</c> family and that it
/// builds whole: Timeless Lotus and Winter Soldier, Bucky Barnes (CR 614.1c, 614.12, 201.5c). They are cast, copied and
/// stripped of abilities in real games; the family's own scenarios are <see cref="EntersTappedProofTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("a copy and an ability loss applied to an own-name enters-tapped line")]
public sealed class GeneratedOwnNameEntersTappedInAGameTests
{
    private const string Lotus = "Timeless Lotus";
    private const string Soldier = "Winter Soldier, Bucky Barnes";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsBoth(int seats) =>
        CardPlayability.RefusedIn([Lotus, Soldier], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    /// <summary>CR 601.2, 614.1c — cast from the hand, each arrives tapped, as it enters and not afterwards.</summary>
    [Theory]
    [InlineData(Lotus, "5")]
    [InlineData(Soldier, "W")]
    public async Task WhenCast_ItEntersTapped(string name, string mana)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        bool? arrivedTapped = null;
        game.Services.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, card) && e.ToZone == ZoneType.Battlefield) arrivedTapped = card.IsTapped;
        });
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsTapped.Should().BeTrue();
        arrivedTapped.Should().BeTrue();
    }

    /// <summary>CR 502.3 — tapped, it pays nothing the turn it arrives; untapped, it adds all five colors.</summary>
    [Fact]
    public async Task TimelessLotus_PaysNothingTapped_AndFiveColorsOnceUntapped()
    {
        using var game = new TestGame();
        var lotus = (Permanent)game.Enter(game.Alice, Lotus);
        var tap = lotus.Abilities.OfType<ManaAbility>().Single();
        lotus.IsTapped.Should().BeTrue();

        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(lotus, tap));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        lotus.Untap();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(lotus, tap))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("WUBRG")));
    }

    /// <summary>CR 707.2, 614.12 — a permanent that enters as a copy has the copied replacement as it enters. The original is
    /// an opponent's, so the legend rule (CR 704.5j) does not remove either.</summary>
    [Theory]
    [InlineData("Clone", "3U", Soldier)]
    [InlineData("Phyrexian Metamorph", "3U", Lotus)]
    public async Task APermanentEnteringAsACopy_EntersTapped(string copier, string mana, string copied)
    {
        using var game = new TestGame();
        game.Place(game.Bob, copied);
        var copy = (Permanent)game.Place(game.Alice, copier, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueChoice(options =>
            [.. options.OfType<ICard>().Where(c => c.Name == copied).Take(1).Cast<object>()]);

        (await game.CastAsync(game.Alice, copy)).Should().BeTrue();
        await game.ResolveAsync();

        copy.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(copy).Name.Should().Be(copied);
        copy.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.12 — an effect that already applies as it would enter takes the ability first: a creature that has
    /// lost its abilities enters untapped, and an artifact is not one.</summary>
    [Fact]
    public void UnderDressDown_TheSoldierHasLostTheAbility_AndTheLotusEntersTapped()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Dress Down");

        ((Permanent)game.Enter(game.Alice, Soldier)).IsTapped.Should().BeFalse();
        ((Permanent)game.Enter(game.Alice, Lotus)).IsTapped.Should().BeTrue("it is not a creature");
    }

    /// <summary>CR 400.7 — a card that leaves and returns is a new object and enters tapped again.</summary>
    [Fact]
    public void Blink_ReturnsTheSameCardTappedWithAFreshIdentity()
    {
        using var game = new TestGame(carol: new TestSeat());
        var soldier = (Permanent)game.Place(game.Bob, Soldier);
        var before = soldier.Ref;

        game.Services.Zones.MoveCard(soldier, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        game.Services.Zones.MoveCard(soldier, ZoneType.Exile, ZoneType.Battlefield, game.Carol);

        soldier.Ref.Should().NotBe(before);
        soldier.Controller.Should().BeSameAs(game.Carol);
        soldier.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task AReplayedCast_StillEntersTapped()
    {
        const int seed = 6519;
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [Soldier], Battlefield: ["Plains"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var original = table.Facade;
        var soldier = original.Alice.Zones.Hand.GetCards().Single(card => card.Name == Soldier);
        await table.RunAsync(table.InMain(() => LiveTable.Cast(soldier)));
        table.Problems.Should().BeEmpty();
        ((Permanent)soldier).IsTapped.Should().BeTrue();

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        var restored = (Permanent)replay.Alice.Zones.Battlefield.GetCards().Single(card => card.InstanceId == soldier.InstanceId);
        restored.IsTapped.Should().BeTrue();
    }

    [Fact]
    public void AnEntryInANestedFork_TapsOnlyTheForkedCard()
    {
        using var game = new TestGame();
        var soldier = (Permanent)game.Place(game.Alice, Soldier, ZoneType.Hand);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(),
            cardRepo: EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(2), _ => new ScriptedAgent(),
            cardRepo: EmbeddedCardRepository.Shared);
        var copied = (Permanent)nested.State.CardMap[soldier.InstanceId];

        using (nested.Game.EnterScope())
            nested.Game.Services.Zones.MoveCard(copied, ZoneType.Hand, ZoneType.Battlefield, nested.State.Players[0]);

        copied.Zone.Should().Be(ZoneType.Battlefield);
        copied.IsTapped.Should().BeTrue();
        fork.State.CardMap[soldier.InstanceId].Zone.Should().Be(ZoneType.Hand);
        soldier.Zone.Should().Be(ZoneType.Hand);
    }
}
