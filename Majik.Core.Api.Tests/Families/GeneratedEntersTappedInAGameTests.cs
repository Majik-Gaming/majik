using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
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
