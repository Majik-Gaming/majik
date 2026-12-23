using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedEntersTappedInAGameTests
{
    private static readonly string[] Names =
        ["Charcoal Diamond", "Fire Diamond", "Marble Diamond", "Moss Diamond", "Sky Diamond", "Wolf Cove Villager"];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsAllSix(int seats) =>
        CardPlayability.RefusedIn(Names, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Theory]
    [InlineData(2)]
    [InlineData(50)]
    [InlineData(100)]
    public void CopiesEnteringTogether_ReceiveOneReplacementEach(int count)
    {
        using var game = new TestGame(carol: new TestSeat());
        var donor = (Permanent)game.Place(game.Alice, "Sky Diamond");
        var moves = game.Record<CardMovedEvent>();

        var tokens = TokenFactory.CreateCopies(donor, game.Carol, count);

        tokens.Should().HaveCount(count);
        moves.Where(e => e.ToZone == ZoneType.Battlefield).Select(e => e.Card).Should().Equal(tokens);
        donor.IsTapped.Should().BeFalse();
        var replacements = game.Services.Replacements.Registered<ZoneMoveIntent>().ToLookup(r => r.EntryAbilitySource);
        replacements[donor].Should().ContainSingle();
        foreach (var token in tokens)
        {
            token.Controller.Should().BeSameAs(game.Carol);
            token.IsTapped.Should().BeTrue();
            token.Abilities.OfType<IManaAbility>().Should().ContainSingle();
            replacements[token].Should().ContainSingle();
        }
    }

    [Fact]
    public void Blink_ReturnsTheSameCardTappedWithAFreshIdentity()
    {
        using var game = new TestGame(carol: new TestSeat());
        var villager = (Permanent)game.Place(game.Bob, "Wolf Cove Villager");
        var before = villager.Ref;

        game.Services.Zones.MoveCard(villager, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        game.Services.Zones.MoveCard(villager, ZoneType.Exile, ZoneType.Battlefield, game.Carol);

        villager.Zone.Should().Be(ZoneType.Battlefield);
        villager.Ref.Should().NotBe(before);
        villager.Owner.Should().BeSameAs(game.Bob);
        villager.Controller.Should().BeSameAs(game.Carol);
        villager.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, ZoneType.Exile)]
    [InlineData(1, ZoneType.Battlefield)]
    public async Task TheEnteringControllerOrdersTappedEntryAndExile(int order, ZoneType destination)
    {
        using var game = new TestGame(carol: new TestSeat());
        var villager = game.Place(game.Bob, "Wolf Cove Villager", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, villager) && move.ToZone == ZoneType.Battlefield && !move.EntersTapped,
            (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Exile untapped entries"));
        var script = game.Script(game.Carol);
        script.QueueReplacementOrder(order);
        var moves = game.Record<CardMovedEvent>();
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        await game.Services.Zones.MoveCardAsync(villager, ZoneType.Hand, ZoneType.Battlefield, context, game.Carol);

        script.ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
        game.Script(game.Bob).ReplacementOrdersAsked.Should().BeEmpty();
        villager.Zone.Should().Be(destination);
        ((Permanent)villager).IsTapped.Should().Be(destination == ZoneType.Battlefield);
        moves.Select(move => move.ToZone).Should().Equal(destination);
    }

    /// <summary>CR 707.2, 614.12 — what enters as a copy has the copied replacement as it enters.</summary>
    [Theory]
    [InlineData("Clone", "3U", "Wolf Cove Villager")]
    [InlineData("Phyrexian Metamorph", "3U", "Sky Diamond")]
    public async Task APermanentEnteringAsACopy_EntersTapped(string copier, string mana, string copied)
    {
        using var game = new TestGame();
        game.Place(game.Alice, copied);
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

    /// <summary>CR 614.12 — an effect that already applies as it would enter takes the ability first.</summary>
    [Fact]
    public void UnderDressDown_TheCreatureHasLostTheAbility_AndEntersUntapped()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Dress Down");

        ((Permanent)game.Enter(game.Alice, "Wolf Cove Villager")).IsTapped.Should().BeFalse();
        ((Permanent)game.Enter(game.Alice, "Sky Diamond")).IsTapped.Should().BeTrue("it is not a creature");
    }

    /// <summary>CR 708.2a, 708.3 — a face-down permanent has no abilities as it enters.</summary>
    [Fact]
    public void Manifested_ItEntersUntapped_AndStaysUntappedWhenTurnedFaceUp()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Wolf Cove Villager"]));

        Permanent? manifested;
        using (game.Game.EnterScope()) manifested = ManifestEffect.Resolve(game.Alice, game.Services.Zones);

        ((Card)SeatCardView.RepresentedCard(manifested!)).PrintedName.Should().Be("Wolf Cove Villager");
        manifested!.Zone.Should().Be(ZoneType.Battlefield);
        manifested.IsTapped.Should().BeFalse();

        // CR 708.8 — turned face up, it does not enter again.
        using (game.Game.EnterScope()) manifested.TryTurnFaceUp(game.Services.Zones).Should().NotBeNull();
        ((Permanent)SeatCardView.RepresentedCard(manifested)).Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)SeatCardView.RepresentedCard(manifested)).IsTapped.Should().BeFalse();
    }

    /// <summary>CR 614.1c, 603.2 — it enters with the status and never becomes tapped: no tap event, and a second
    /// replacement that says untapped is ordered by its controller, the last one applied deciding (CR 616.1).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AgainstAnEntersUntappedReplacement_TheLastAppliedDecides_AndNothingBecomesTapped(int order)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Game.CreateCard(game.Alice, "Sky Diamond");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { EntersTapped = false }, tag: "enters untapped"));
        game.Script(game.Alice).QueueReplacementOrder(order);
        var taps = game.Record<PermanentTappedEvent>();

        await game.EnterAsync(game.Alice, card);

        game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        card.IsTapped.Should().Be(order == 1);
        taps.Should().BeEmpty();
    }

    [Fact]
    public async Task ASpellOnTheStack_EntersTappedIndependentlyInANestedFork()
    {
        using var live = new TestGame(carol: new TestSeat());
        var card = (Permanent)live.Place(live.Alice, "Fire Diamond", ZoneType.Hand);
        live.AddMana(live.Alice, "2");
        (await live.CastAsync(live.Alice, card)).Should().BeTrue();

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        var copy = (Permanent)child.State.CardMap[card.InstanceId];
        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.IsTapped.Should().BeTrue();
        parent.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Stack);
        card.Zone.Should().Be(ZoneType.Stack);

        await live.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsTapped.Should().BeTrue();
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
