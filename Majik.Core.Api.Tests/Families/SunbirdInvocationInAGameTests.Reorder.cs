using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SunbirdInvocationInAGameTests
{
    // CR 701.20d. Reordering ends the reveal even if the physical card is still in the library.
    [Fact]
    public async Task ShufflingDuringSelectionEndsSightAndRefusesTheOldChoice()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Grizzly Bears", "Island", "Mountain", "Plains");
        var before = cards.Cast<Card>().Select(card => card.Ref).ToArray();
        var casts = game.Record<SpellCastEvent>();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        bool? stillVisible = null;
        string? refusal = null;
        game.Script(you).QueueFromRevealed((shown, legal) =>
        {
            var chosen = Assert.Single(legal);
            Assert.Same(cards[1], chosen);
            Assert.All(shown, card => Assert.True(SeatCardView.Of(game.Bob, card).MayKnowFace));
            var offer = EffectCast.WithoutPaying(3).ForRevealedLibraryObject(before[1]);
            var whyNot = game.Context(you).WhyNotCastWhileResolving!;
            Assert.Null(whyNot(you, chosen, offer));
            LibraryShuffle.ShuffleLibrary(you, "during selection");
            stillVisible = shown.Any(card => SeatCardView.Of(game.Bob, card).MayKnowFace);
            refusal = whyNot(you, chosen, offer);
            return chosen;
        });

        var original = await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(casts).Spell.Card);
        Assert.False(stillVisible);
        Assert.Contains("no longer the revealed card", refusal);
        Assert.Equal(Shuffled(cards), you.Zones.Library.CardsView);
        Assert.All(before[..2], reference => Assert.Null(game.Game.TryGet(reference)));
        Assert.Equal(before[2..], cards.Skip(2).Cast<Card>().Select(card => card.Ref));
    }

    [Fact]
    public async Task ShufflingDuringPaymentLeavesTheLiftedSpellAloneAndDoesNotBottomTheShuffledRemainder()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var victim = game.Place(you, "Llanowar Elves");
        game.Place(you, "Grizzly Bears");
        var cards = SeedLibrary(game, you, "Forest", "Village Rites", "Island", "Mountain", "Plains", "Swamp");
        var forest = (Card)cards[0];
        var rites = (Card)cards[1];
        var before = forest.Ref;
        var casts = game.Record<SpellCastEvent>();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        bool? stillVisible = null;
        game.Script(you).QueueFromRevealed((_, legal) => Assert.Single(legal));
        game.Script(you).QueueChoice(options =>
        {
            Assert.Contains(victim, options);
            Assert.DoesNotContain(rites, you.Zones.Library.CardsView);
            Assert.True(SeatCardView.Of(game.Bob, forest).MayKnowFace);
            var lifted = rites.Ref;
            LibraryShuffle.ShuffleLibrary(you, "during payment");
            Assert.Equal(lifted, rites.Ref);
            stillVisible = SeatCardView.Of(game.Bob, forest).MayKnowFace;
            return [victim];
        });

        var original = await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        Assert.Equal<ICard>([original, rites], casts.Select(cast => cast.Spell.Card));
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Graveyard, rites.Zone);
        Assert.Equal(2, you.Zones.Hand.Count);
        Assert.Equal(Shuffled(cards.Except([rites])), you.Zones.Hand.CardsView.Concat(you.Zones.Library.CardsView));
        Assert.False(stillVisible);
        Assert.NotEqual(before, forest.Ref);
    }

    [Fact]
    public async Task ShuffleAfterPaymentReversalSurvivesDispatchCleanup()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Opt", "Island", "Mountain", "Plains", "Swamp");
        var opt = (Card)cards[1];
        var revealed = opt.Ref;
        var casts = game.Record<SpellCastEvent>();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        game.Script(you).QueueFromRevealed((_, legal) => Assert.Single(legal));
        var original = await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.Place(you, "Lotus Petal");
        game.Script(you).QueueMana(PaymentAnswer.Cancelled);
        ObjectRef[]? shuffled = null;
        ObjectRef[] Library() => you.Zones.Library.CardsView.Cast<Card>().Select(c => c.Ref).ToArray();
        game.Services.EventBus.Subscribe<CastReversedEvent>(reversal =>
        {
            Assert.Same(opt, reversal.Card);
            Assert.Equal(revealed, opt.Ref);
            Assert.True(SeatCardView.Of(game.Bob, opt).MayKnowFace);
            LibraryShuffle.ShuffleLibrary(you, "after payment reversal");
            shuffled = Library();
            Assert.Null(game.Game.TryGet(revealed));
        });

        await game.ResolveAsync();

        Assert.NotNull(shuffled);
        Assert.Equal(shuffled, Library());
        Assert.Null(game.Game.TryGet(revealed));
        Assert.False(SeatCardView.Of(game.Bob, opt).MayKnowFace);
        var offer = EffectCast.WithoutPaying(3).ForRevealedLibraryObject(revealed);
        Assert.NotNull(game.Context(you).WhyNotCastWhileResolving!(you, opt, offer));
        Assert.Same(original, Assert.Single(casts).Spell.Card);
    }

    // CR 712.6a, 734.1. Reversal restores the physical double-faced card before any observer acts.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BackFaceCancellationRestoresTheRevealedFrontBeforeReversal(bool shuffleAfterReversal, bool shuffleDuringPayment)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Birgi, God of Storytelling", "Island", "Mountain", "Plains", "Swamp");
        var revealed = cards.Cast<Card>().Select(card => card.Ref).ToArray();
        var front = cards[1];
        var offer = EffectCast.WithoutPaying(6).ForRevealedLibraryObject(revealed[1]);
        var casts = game.Record<SpellCastEvent>();
        var reversals = game.Record<CastReversedEvent>();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        game.Script(you).QueueFromRevealed((_, legal) => Assert.Single(legal));
        var original = await ScenarioKit.Cast(game, you, "Colossal Dreadmaw", "4GG");
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.Place(you, "Lotus Petal");
        game.Script(you).QueueMode(1);
        var remaining = Shuffled(cards.Where(card => card != front));
        var beforeReversal = shuffleDuringPayment ? remaining.Take(1).Append(front).Concat(remaining.Skip(1)) : cards;
        game.Script(you).QueueMana(_ =>
        {
            if (shuffleDuringPayment) LibraryShuffle.ShuffleLibrary(you, "while the back face is lifted");
            return PaymentAnswer.Cancelled;
        });
        ObjectRef[]? shuffled = null;
        ObjectRef[] Library() => you.Zones.Library.CardsView.Cast<Card>().Select(card => card.Ref).ToArray();
        var whyNot = game.Context(you).WhyNotCastWhileResolving!;
        Exception? observerFailure = null;
        game.Services.EventBus.Subscribe<CastReversedEvent>(reversal => observerFailure = Record.Exception(() =>
        {
            Assert.Equal("Harnfel, Horn of Bounty", reversal.Card.Name);
            Assert.Equal(beforeReversal, you.Zones.Library.CardsView);
            Assert.Equal(revealed[1], ((Card)front).Ref);
            foreach (var (card, reference) in cards.Zip(revealed))
            {
                bool visible = !shuffleDuringPayment || card == front;
                Assert.Equal(visible, SeatCardView.Of(game.Bob, card).MayKnowFace);
                Assert.Same(visible ? card : null, game.Game.TryGet(reference));
            }
            Assert.Null(whyNot(you, front, offer));
            if (!shuffleAfterReversal) return;

            LibraryShuffle.ShuffleLibrary(you, "after back-face reversal");
            shuffled = Library();
            Assert.All(revealed, reference => Assert.Null(game.Game.TryGet(reference)));
            Assert.All(cards, card => Assert.False(SeatCardView.Of(game.Bob, card).MayKnowFace));
            Assert.Contains("no longer the revealed card", whyNot(you, front, offer));
        }));

        await game.ResolveAsync();

        Assert.Single(reversals);
        Assert.Null(observerFailure);
        Assert.Same(original, Assert.Single(casts).Spell.Card);
        Assert.Equal(shuffleDuringPayment ? remaining.Append(front) : Shuffled(cards), you.Zones.Library.CardsView);
        if (shuffleAfterReversal) Assert.Equal(shuffled, Library());
        Assert.All(revealed, reference => Assert.Null(game.Game.TryGet(reference)));
        Assert.All(cards, card => Assert.False(SeatCardView.Of(game.Bob, card).MayKnowFace));
        Assert.Contains("no longer the revealed card", whyNot(you, front, offer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeclineOrCancellationBottomsTheOriginalPairOnceAndEndsOnlyTheirIdentities(bool cancel)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Opt", "Island", "Mountain");
        var before = cards.Cast<Card>().Select(card => card.Ref).ToArray();
        GameRandomRegistry.Set(you, new GameRandom(Seed));
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();
        var reversals = game.Record<CastReversedEvent>();
        game.Script(you).QueueFromRevealed((_, legal) =>
        {
            Assert.Same(cards[1], Assert.Single(legal));
            return cancel ? cards[1] : null;
        });
        var original = await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        if (cancel)
        {
            game.Place(game.Bob, "Thalia, Guardian of Thraben");
            game.Place(you, "Lotus Petal");
            game.Script(you).QueueMana(PaymentAnswer.Cancelled);
            game.Services.EventBus.Subscribe<CastReversedEvent>(reversal =>
            {
                Assert.Same(cards[1], reversal.Card);
                Assert.Equal(before[1], ((Card)reversal.Card).Ref);
                Assert.True(SeatCardView.Of(game.Bob, reversal.Card).MayKnowFace);
                Assert.Equal<ICard>(cards, you.Zones.Library.CardsView);
            });
        }
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(casts).Spell.Card);
        Assert.Equal(cancel ? 1 : 0, reversals.Count);
        Assert.DoesNotContain(moves, move => cards.Contains(move.Card));
        Assert.Equal(cards.Skip(2).Concat(Shuffled(cards.Take(2))), you.Zones.Library.CardsView);
        Assert.All(cards, card => Assert.False(SeatCardView.Of(game.Bob, card).MayKnowFace));
        Assert.All(before[..2], reference => Assert.Null(game.Game.TryGet(reference)));
        Assert.Equal(before[2..], cards.Skip(2).Cast<Card>().Select(card => card.Ref));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DrawingOrBottomingJustTheFirstCardPreservesTheSecondCardsPermission(bool draw)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Invocation);
        var cards = SeedLibrary(game, you, "Forest", "Grizzly Bears", "Island");
        var before = cards.Cast<Card>().Select(card => card.Ref).ToArray();
        game.Script(you).QueueFromRevealed((_, legal) =>
        {
            if (draw) Assert.Same(cards[0], Assert.Single(Fx.DrawCardsForTests(you, 1)));
            else ScryAction.PutBack(you, 1, new([cards[0]], []));
            Assert.False(SeatCardView.Of(game.Bob, cards[0]).MayKnowFace);
            Assert.Null(game.Game.TryGet(before[0]));
            Assert.Equal(before[1], ((Card)cards[1]).Ref);
            Assert.True(SeatCardView.Of(game.Bob, cards[1]).MayKnowFace);
            return Assert.Single(legal);
        });

        await ScenarioKit.Cast(game, you, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[1].Zone);
        Assert.Equal(before[2], ((Card)cards[2]).Ref);
        Assert.Equal<ICard>(draw ? [cards[2]] : [cards[2], cards[0]], you.Zones.Library.CardsView);
    }
}
