using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Random;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Simulation;

public sealed class SeatForkInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Battlefield)]
    public void HiddenPrintDoesNotChooseTheFork(ZoneType zone)
    {
        Assert.Equal(Fingerprint("Grizzly Bears"), Fingerprint("Forest"));
        Assert.Equal(Fingerprint("Forest"), Fingerprint("Rest in Peace"));

        string Fingerprint(string hiddenPrint)
        {
            using var game = new TestGame();
            var card = game.Place(game.Bob, hiddenPrint, zone == ZoneType.Exile ? ZoneType.Library : zone);
            if (zone == ZoneType.Exile) game.Services.Zones.ExileFaceDown(card, ZoneType.Library, [game.Bob], game.Bob);
            if (zone == ZoneType.Battlefield) ((Permanent)card).MarkFaceDown();

            var fork = Fork(game.Game, card, "Elvish Mystic");
            var assigned = fork.Players[1].Zones.GetZone(zone).CardsView.Single();
            Assert.Equal("Elvish Mystic", assigned is ManifestedCreature wrapper ? wrapper.UnderlyingCard.Name : assigned.Name);
            return $"{assigned.Zone}/{assigned.Name}/{assigned is Permanent p && p.IsFaceDown}";
        }
    }

    [Fact]
    public void AChildForkReplacesTheAssignmentAndBounceRevealsOnlyThatPrint()
    {
        using var game = new TestGame(bob: new(Deck: ["Forest"]));
        var hidden = ManifestEffect.Resolve(game.Bob, game.Services.Zones)!;
        var first = Fork(game.Game, hidden, "Grizzly Bears");
        var parent = Assert.IsType<ManifestedCreature>(first.Players[1].Zones.Battlefield.CardsView.Single());

        var child = Fork(first, parent, "Elvish Mystic");
        var assigned = Assert.IsType<ManifestedCreature>(child.Players[1].Zones.Battlefield.CardsView.Single());
        using var scope = child.EnterScope();
        Assert.Equal("Elvish Mystic", assigned.TryTurnFaceUp()?.Name);
        child.Services.Zones.MoveCard(assigned.UnderlyingCard, ZoneType.Battlefield, ZoneType.Hand, child.Players[1]);
        Assert.Equal("Elvish Mystic", child.Players[1].Zones.Hand.CardsView.Single().Name);
        Assert.Equal("Forest", hidden.UnderlyingCard.Name);
        Assert.True(parent.IsFaceDown);
    }

    [Fact]
    public void AssignmentsMustCoverExactlyTheUnseenCards()
    {
        using var game = new TestGame();
        var known = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var hidden = game.Place(game.Bob, "Forest", ZoneType.Hand);
        Assert.Throws<ArgumentException>(() => Fork(game.Game, known, "Island"));
        Assert.Throws<ArgumentException>(() => GameBuilder.TryBuildSeatCopy(
            game.Players, new(game.Alice, new Dictionary<ICard, string>()), out _, out _));
        using var reveal = HandReveals.RevealToAll([hidden]);
        Assert.True(GameBuilder.TryBuildSeatCopy(game.Players, new(game.Alice, new Dictionary<ICard, string>()),
            out var copy, out _));
        Assert.Equal("Forest", copy!.Value.Game.Players[1].Zones.Hand.CardsView.Single().Name);
    }

    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Forest")]
    [InlineData("Rest in Peace")]
    public void CloakKeepsItsPublicStateAndTheAssignedTurnUpCost(string hiddenPrint)
    {
        using var game = new TestGame(bob: new(Deck: [hiddenPrint]));
        var hidden = CloakEffect.Cloak(game.Bob, game.Services.Zones)!;
        hidden.Tap();
        hidden.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var fork = Fork(game.Game, hidden, "Elvish Mystic");
        var assigned = Assert.IsType<ManifestedCreature>(fork.Players[1].Zones.Battlefield.CardsView.Single());
        Assert.True(assigned.IsTapped);
        // Its public handle is the copy's own, and is not the id of the card under it (CR 708.5).
        Assert.Equal(assigned.InstanceId, assigned.FaceDownId);
        Assert.NotEqual(hidden.FaceDownId, assigned.FaceDownId);
        Assert.NotEqual(assigned.FaceDownId, assigned.Ref.CardId);
        Assert.Equal(hidden.GetEffectivePower(), assigned.GetEffectivePower());
        Assert.Equal("{G}", assigned.TurnUpManaCost);
        Assert.Equal(hidden.EffectiveAbilities.Select(a => a.ToString()), assigned.EffectiveAbilities.Select(a => a.ToString()));
    }

    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Rest in Peace")]
    public void AConcealedStackSpellRefusesBeforeCreatingAgents(string print)
    {
        using var game = new TestGame();
        var hidden = (Permanent)game.Game.CreateCard(game.Bob, print);
        hidden.MarkFaceDown();
        game.PushSpell(game.Bob, hidden);
        var plan = new SeatForkPlan(game.Alice, new Dictionary<ICard, string> { [hidden] = "Forest" });
        Assert.False(SandboxGame.TryFromSeat(game.Players, plan, new GameRandom(1),
            _ => throw new InvalidOperationException("A refused copy was evaluated."),
            out var copy, out _, out var refusal, game.Services.Stack));
        Assert.Null(copy);
        Assert.Equal(SeatForkRefusal.StackEntry, refusal);
    }

    [Fact]
    public void LookedAtCardsInExileAndOnTopStayReal()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Elvish Mystic", "Forest"]));
        var exiled = game.Bob.Zones.Library.CardsView[0];
        game.Services.Zones.ExileFaceDown(exiled, ZoneType.Library, [game.Alice], game.Bob);
        using var grant = HiddenZoneReveals.Show([game.Bob.Zones.Library.CardsView[0]], ZoneType.Library, [game.Alice]);
        var ownLibrary = game.Alice.Zones.Library.CardsView[0];
        var fork = Fork(game.Game, ownLibrary, "Swamp");
        Assert.Equal("Elvish Mystic", fork.Players[1].Zones.Exile.CardsView.Single().Name);
        Assert.Equal("Forest", fork.Players[1].Zones.Library.CardsView.Single().Name);
        Assert.Equal("Swamp", fork.Players[0].Zones.Library.CardsView.Single().Name);
    }

    [Fact]
    public async Task PublicAuraGrantAndItsUndoFollowTheSubstitute()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Enter(game.Bob, "Forest");
        var troll = (Permanent)game.Enter(game.Bob, "Old-Growth Troll");
        game.Script(game.Bob).QueueFromPile(_ => forest);
        game.Services.Zones.MoveCard(troll, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        var aura = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(card => card.HasSubtype(CardSubtype.Aura));
        aura.MarkFaceDown();
        game.Services.Effects.SyncAbilityGrants();
        var granted = forest.Abilities.OfType<ActivatedAbility>().Count();
        Assert.True(granted > 0);

        var parent = Fork(game.Game, aura, "Island");
        var parentAura = parent.Players[1].Zones.Battlefield.CardsView.OfType<ManifestedCreature>().Single();
        var child = Fork(parent, parentAura, "Mountain");
        var childAura = child.Players[1].Zones.Battlefield.CardsView.OfType<ManifestedCreature>().Single();
        var childForest = Assert.IsType<Land>(childAura.AttachedTo);
        Assert.Equal(granted, childForest.Abilities.OfType<ActivatedAbility>().Count());

        using var scope = child.EnterScope();
        child.Services.Zones.MoveCard(childAura, ZoneType.Battlefield, ZoneType.Hand);
        Assert.Empty(childForest.Abilities.OfType<ActivatedAbility>());
        Assert.Equal("Mountain", child.Players[1].Zones.Hand.CardsView.Single().Name);
        Assert.Equal(granted, forest.Abilities.OfType<ActivatedAbility>().Count());
    }

    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Rest in Peace")]
    public void AnExistingCopyEffectRefusesIndependentlyOfTheConcealedPrint(string print)
    {
        using var game = new TestGame();
        var hidden = (Permanent)game.Place(game.Bob, print);
        var visible = (Permanent)game.Place(game.Alice, "Savannah Lions");
        CopyEffects.RegisterCopy(game.Services.Effects, hidden, visible);
        hidden.MarkFaceDown();
        var plan = new SeatForkPlan(game.Alice, new Dictionary<ICard, string> { [hidden] = "Forest" });
        Assert.False(GameBuilder.TryBuildSeatCopy(game.Players, plan, out var copy, out var refusal));
        Assert.Null(copy);
        Assert.Equal(SeatForkRefusal.CopyEffect, refusal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void OnlyTheNewControllerKnowsAStolenFaceDownCard(int seats)
    {
        using var game = new TestGame(carol: new(), dave: seats == 5 ? new() : null, erin: seats == 5 ? new() : null);
        var hidden = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        hidden.MarkFaceDown();
        hidden.ChangeController(game.Bob);
        foreach (var viewer in game.Players)
        {
            var assignments = new Dictionary<ICard, string>();
            if (viewer != game.Bob) assignments.Add(hidden, "Forest");
            Assert.True(GameBuilder.TryBuildSeatCopy(game.Players, new(viewer, assignments), out var copy, out var handles, out _));
            var card = handles!.CopyOf(hidden)!;
            Assert.Same(hidden, handles.LiveOf(card));
            Assert.Same(card, copy!.Value.State.CardMap[card.InstanceId]);
            Assert.Same(copy!.Value.State.PlayerFor(game.Bob), card.Controller);
            Assert.Same(copy.Value.State.PlayerFor(game.Alice), card.Owner);
            Assert.Equal(viewer == game.Bob, card is not ManifestedCreature);
        }
    }

    private static Game.Game Fork(Game.Game game, ICard hidden, string assigned)
    {
        var plan = new SeatForkPlan(game.Players[0], new Dictionary<ICard, string> { [hidden] = assigned });
        Assert.True(GameBuilder.TryBuildSeatCopy(game.Players, plan, out var copy, out var refusal), refusal.ToString());
        return copy!.Value.Game;
    }
}
