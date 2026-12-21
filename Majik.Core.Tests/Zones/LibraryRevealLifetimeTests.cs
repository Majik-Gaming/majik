using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Zones;

[Trait("Category", "Guard")]
public sealed class LibraryRevealLifetimeTests
{
    [Theory]
    [InlineData("Mosswort Bridge")]
    [InlineData("Satyr Wayfinder")]
    [InlineData("Ureni of the Unwritten")]
    [InlineData("Loot, Exuberant Explorer")]
    public async Task ANewRevealAfterAShuffleCannotSupplyAnOldPickOrItsRemainder(string name)
    {
        using var game = new TestGame(new(Deck: ["Universal Automaton", "Forest", "Island", "Swamp", "Plains"]));
        var owner = game.Alice;
        var picked = owner.Zones.Library.CardsView[name == "Satyr Wayfinder" ? 1 : 0];
        var script = game.Script(owner);
        ICard[]? shuffled = null;
        ICard Choose(IReadOnlyList<ICard> options)
        {
            Assert.Contains(picked, options);
            Assert.True(SeatCardView.Of(owner, picked).MayKnowFace);
            owner.Zones.Library.Shuffle(new GameRandom(19));
            Assert.False(SeatCardView.Of(owner, picked).MayKnowFace);
            shuffled = owner.Zones.Library.CardsView.ToArray();
            HiddenZoneReveals.DuringInstruction(picked, ZoneType.Library, owner);
            Assert.True(SeatCardView.Of(game.Bob, picked).MayKnowFace);
            return picked;
        }

        if (name is "Mosswort Bridge" or "Satyr Wayfinder")
            script.QueueFromRevealed((_, legal) => Choose(legal));
        else script.QueueLibraryPick(Choose);
        if (name == "Loot, Exuberant Explorer")
        {
            game.Place(owner, "Forest");
            var loot = (Permanent)game.Place(owner, name);
            loot.ClearSummoningSickness();
            game.AddMana(owner, "4GG");
            Assert.True(await game.ActivateAsync(owner, Assert.Single(loot.Abilities.OfType<IActivatedAbility>())));
        }
        else game.Enter(owner, name);
        await game.ResolveAsync();

        Assert.NotNull(shuffled);
        Assert.Equal(shuffled, owner.Zones.Library.CardsView);
        Assert.False(SeatCardView.Of(game.Bob, picked).MayKnowFace);
        var after = ((Card)picked).Ref;
        owner.Zones.Library.Shuffle(new GameRandom(19));
        Assert.Equal(after, ((Card)picked).Ref); // The second instruction has expired.
    }

    [Fact]
    public async Task AShuffleDuringPublicationEndsTheRevealBeforeAnotherEventOrChoice()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]));
        var owner = game.Alice;
        var events = game.Record<CardRevealedEvent>();
        ICard[]? shuffled = null;
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ =>
        {
            owner.Zones.Library.Shuffle(new GameRandom(19));
            shuffled = owner.Zones.Library.CardsView.ToArray();
        });
        game.Script(owner).QueueFromRevealed((_, _) => throw new InvalidOperationException("The reveal ended."));
        game.Enter(owner, "Satyr Wayfinder");
        await game.ResolveAsync();
        Assert.Single(events);
        Assert.NotNull(shuffled);
        Assert.Equal(shuffled, owner.Zones.Library.CardsView);
    }

    [Fact]
    public void ReorderingAPrivateLookInAForkEndsOnlyThatForksGrant()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]));
        var original = (Card)game.Alice.Zones.Library.CardsView[1];
        using var looking = HiddenZoneReveals.Show([original], ZoneType.Library, [game.Bob]);
        var copy = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent());
        var before = original.Ref;
        using (copy.UncheckedDriver.Open())
        {
            var owner = copy.Game.Players.Single(player => player.Id == game.Alice.Id);
            var viewer = copy.Game.Players.Single(player => player.Id == game.Bob.Id);
            var cards = owner.Zones.Library.CardsView.Cast<Card>().ToArray();
            var refs = cards.Select(card => card.Ref).ToArray();
            Assert.Equal(original.Ref, refs[1]);
            Assert.True(SeatCardView.Of(viewer, cards[1]).MayKnowFace);
            Assert.False(SeatCardView.Of(owner, cards[1]).MayKnowFace);
            using (var showing = HiddenZoneReveals.Show([cards[0]], ZoneType.Library))
            {
                _ = cards[0].Abilities; // Bind the copied card after the reveal began.
                Assert.True(showing.Shows(cards[0]));
            }
            Assert.False(SeatCardView.Of(viewer, cards[0]).MayKnowFace);

            ScryAction.PutBack(owner, 2, new([], [cards[1], cards[0]]));

            Assert.Equal<ICard>([cards[1], cards[0], cards[2]], owner.Zones.Library.CardsView);
            Assert.False(SeatCardView.Of(viewer, cards[1]).MayKnowFace);
            Assert.NotEqual(refs[1], cards[1].Ref);
            Assert.Equal(refs[0], cards[0].Ref);
            Assert.Equal(refs[2], cards[2].Ref);
        }
        Assert.True(SeatCardView.Of(game.Bob, original).MayKnowFace);
        Assert.Equal(before, original.Ref);
        Assert.Same(original, game.Alice.Zones.Library.CardsView[1]);
    }

    [Theory]
    [InlineData("Courser of Kruphix", true)]
    [InlineData("Mystic Forge", false)]
    public void AStandingEffectShowsTheNewTopIndependentlyOfTheOldObject(string source, bool publicly)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]));
        var owner = game.Alice;
        game.Place(owner, source);
        var cards = owner.Zones.Library.CardsView.Cast<Card>().ToArray();
        var refs = cards.Select(card => card.Ref).ToArray();
        Assert.True(SeatCardView.Of(owner, cards[0]).MayKnowFace);

        ScryAction.PutBack(owner, 1, new([cards[0]], []));

        Assert.NotEqual(refs[0], cards[0].Ref);
        Assert.False(SeatCardView.Of(owner, cards[0]).MayKnowFace);
        Assert.Equal(refs[1], cards[1].Ref);
        Assert.True(SeatCardView.Of(owner, cards[1]).MayKnowFace);
        Assert.Equal(publicly, SeatCardView.Of(game.Bob, cards[1]).MayKnowFace);
    }

    [Fact]
    public void OverlappingGrantsEndBeforeShuffleObserversAndCannotHideALaterReveal()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]));
        var top = (Card)game.Alice.Zones.Library.CardsView[0];
        var original = top.Ref;
        var observed = false;
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ =>
        {
            observed = true;
            Assert.Null(game.Game.TryGet(original));
            Assert.All(game.Players, player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));
        });
        var showing = HiddenZoneReveals.Show([top], ZoneType.Library);
        var looking = HiddenZoneReveals.Show([top], ZoneType.Library, [game.Alice]);
        LibraryShuffle.ShuffleLibrary(game.Alice, "overlapping grants");
        Assert.True(observed);
        Assert.Equal(original.Incarnation + 1, top.Ref.Incarnation);
        var after = top.Ref;
        using (HiddenZoneReveals.Show([top], ZoneType.Library, [game.Bob]))
        {
            showing.Dispose();
            looking.Dispose();
            Assert.True(SeatCardView.Of(game.Bob, top).MayKnowFace);
            Assert.False(SeatCardView.Of(game.Alice, top).MayKnowFace);
        }
        game.Alice.Zones.Library.Shuffle(new GameRandom(19));
        Assert.Equal(after, top.Ref);
    }

    [Fact]
    public async Task ReversingAPaymentCannotRestoreARevealEndedByAShuffle()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain"]));
        var owner = game.Alice;
        var top = (Card)owner.Zones.Library.CardsView[0];
        var original = top.Ref;
        using var showing = HiddenZoneReveals.Show([top], ZoneType.Library);
        var creature = game.Place(owner, new Creature("Payment", "", 2, 2));
        var source = game.Place(owner, new Creature("Source", "", 2, 2));
        var ability = new ActivatedAbility(source, owner,
            costs: [AdditionalCost.Sacrifice(creature), AdditionalCost.Tap(creature)]);
        source.AddAbility(ability);
        game.SetTurn(owner);
        ICard[]? shuffled = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card != creature || move.ToZone != ZoneType.Graveyard) return;
            owner.Zones.Library.Shuffle(new GameRandom(19));
            shuffled = owner.Zones.Library.CardsView.ToArray();
            Assert.NotEqual(original, top.Ref);
        });

        Assert.False(await game.ActivateAsync(owner, ability));

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.NotNull(shuffled);
        Assert.Equal(shuffled, owner.Zones.Library.CardsView);
        Assert.NotEqual(original, top.Ref);
        Assert.False(SeatCardView.Of(game.Bob, top).MayKnowFace);
    }
}
