using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Primitives;

/// <summary>
/// CR 603.2c, 603.10a — the cards discarded at the same time share one <see cref="SimultaneousDiscards"/>,
/// complete before the first of them is announced.
/// </summary>
public sealed class DiscardBatchTests
{
    [Fact]
    public void TwoCardsDiscardedTogether_ShareOneBatch_AlreadyCompleteWhenTheFirstIsAnnounced()
    {
        using var game = new TestGame();
        var first = InHand(game, "Memnite");
        var second = InHand(game, "Grizzly Bears");
        var batches = new List<(SimultaneousDiscards Batch, int Count)>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(e => batches.Add((e.Together, e.Together.Discards.Count)));

        using (game.Services.Zones.Simultaneously())
        {
            Fx.DiscardCard(game.Alice, first, wasCost: false);
            Fx.DiscardCard(game.Alice, second, wasCost: false);
        }

        batches.Select(b => b.Count).Should().Equal(2, 2);
        batches[0].Batch.Should().BeSameAs(batches[1].Batch);
        batches[0].Batch.Of(game.Alice).Select(d => d.Card).Should().Equal(first, second);
        batches[0].Batch.Of(game.Bob).Should().BeEmpty();
    }

    [Fact]
    public void ALoneDiscard_IsABatchOfOne()
    {
        using var game = new TestGame();
        var card = InHand(game, "Memnite");
        var discards = game.Record<DiscardedEvent>();

        Fx.DiscardCard(game.Alice, card, wasCost: false);

        var discarded = discards.Should().ContainSingle().Subject;
        discarded.Together.Discards.Should().ContainSingle().Which.Should().BeSameAs(discarded);
        discarded.Together.Should().BeSameAs(discarded.Together);
    }

    /// <summary>CR 614.6 — a discard replaced by nothing never happened: it is not part of the event.</summary>
    [Fact]
    public void ADiscardThatDoesNotHappen_IsNotInTheBatch()
    {
        using var game = new TestGame();
        var kept = InHand(game, "Memnite");
        var lost = InHand(game, "Grizzly Bears");
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, kept),
            (_, _) => null));
        var discards = game.Record<DiscardedEvent>();

        using (game.Services.Zones.Simultaneously())
        {
            Fx.DiscardCard(game.Alice, kept, wasCost: false);
            Fx.DiscardCard(game.Alice, lost, wasCost: false);
        }

        kept.Zone.Should().Be(ZoneType.Hand);
        discards.Should().ContainSingle().Which.Together.Discards.Should().ContainSingle()
            .Which.Card.Should().BeSameAs(lost);
    }

    /// <summary>"You" and "a player" abilities fire once for each discarding player of an event; "one or more
    /// players" once in all.</summary>
    [Fact]
    public void AnAbilityOccursOncePerDiscarder_OrOnceAcrossPlayers()
    {
        using var game = new TestGame();
        var first = InHand(game, "Memnite");
        var second = InHand(game, "Grizzly Bears", bob: true);
        var discards = game.Record<DiscardedEvent>();
        using (game.Services.Zones.Simultaneously())
        {
            Fx.DiscardCard(game.Alice, first, wasCost: false);
            Fx.DiscardCard(game.Bob, second, wasCost: false);
        }
        var batch = discards[0].Together;
        // Placed afterwards, so the trigger manager has not asked about it.
        var ability = game.Place(game.Alice, "Marauding Mako").Abilities.OfType<ITriggeredAbility>().Single();

        batch.FirstOccurrenceOf(ability, game.Alice).Should().BeTrue();
        batch.FirstOccurrenceOf(ability, game.Alice).Should().BeFalse();
        batch.FirstOccurrenceOf(ability, game.Bob).Should().BeTrue();
        batch.FirstOccurrenceOf(ability, null).Should().BeTrue();
        batch.FirstOccurrenceOf(ability, null).Should().BeFalse();
    }

    /// <summary>CR 514.1 — the cleanup step's excess is one discard event.</summary>
    [Fact]
    public async Task TheCleanupDiscard_IsOneBatch()
    {
        using var game = new TestGame();
        for (var i = 0; i < 10; i++) InHand(game, "Plains");
        foreach (var player in game.Players)
            game.Place(player, "Plains", ZoneType.Library);
        var discards = game.Record<DiscardedEvent>();

        await game.RunTurnAsync(game.Alice);

        discards.Should().HaveCount(4, "ten cards and the turn's draw, over a maximum hand size of seven");
        discards.Select(d => d.Together).Distinct().Should().ContainSingle();
    }

    /// <summary>CR 603.2c, 614.6: inside a wider simultaneous move the cards have not left yet, and still count as discarded.</summary>
    [Fact]
    public void CardsDiscardedInsideAWiderMove_AreCounted()
    {
        using var game = new TestGame();
        Card[] cards = [InHand(game, "Memnite"), InHand(game, "Grizzly Bears")];
        int count;

        using (game.Services.Zones.Simultaneously()) count = DiscardChoice.Together(cards);

        count.Should().Be(2);
        cards.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
    }

    private static Card InHand(TestGame game, string name, bool bob = false) =>
        (Card)game.Place(bob ? game.Bob : game.Alice, name, ZoneType.Hand);
}
