using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TopOrderThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Case the Joint", 1, OpponentWordings.EachPlayer)]
    public async Task CaseTheJointLooksAtAllThreeLibrariesAfterDrawing()
    {
        using var game = Game();
        var before = game.Alice.Zones.Library.CardsView.ToArray();
        var looks = game.Record<CardRevealedEvent>();
        var spell = game.Place(game.Alice, "Case the Joint", ZoneType.Hand);
        game.AddMana(game.Alice, "3U");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(before.Take(2), game.Alice.Zones.Hand.CardsView);
        Assert.Equal(game.Players, looks.Select(look => look.Player));
        Assert.All(looks, look =>
        {
            Assert.Equal(new[] { game.Alice }, look.Viewers);
            Assert.Same(look.Player.Zones.Library.CardsView[0], look.Card);
        });
        Assert.Same(before[2], looks[0].Card);
    }

    [Fact]
    [ThreeSeatProof("Cruel Fate", 1, OpponentWordings.TargetOpponent)]
    public async Task CruelFateMovesOneAndOrdersOnlyTheThirdSeatsLibrary()
    {
        using var game = Game();
        var before = game.Carol.Zones.Library.CardsView.ToArray();
        var looks = game.Record<CardRevealedEvent>();
        var spell = game.Place(game.Alice, "Cruel Fate", ZoneType.Hand);
        game.AddMana(game.Alice, "4U");
        game.Script(game.Alice).QueueLibraryPick(options => options[2]);
        game.Script(game.Alice).QueueChoice(options => [.. options.Reverse()]);

        Assert.True(await game.CastAsync(game.Alice, spell, game.Carol));
        await game.ResolveAsync();

        AssertPrivateLook(game, looks, before[..5]);
        Assert.Equal(new[] { before[2] }, game.Carol.Zones.Graveyard.CardsView);
        Assert.Equal(new[] { before[4], before[3], before[1], before[0], before[5] }, game.Carol.Zones.Library.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Precognition", 1, OpponentWordings.TargetOpponent)]
    public async Task PrecognitionCanBottomTheThirdSeatsTopCard()
    {
        using var game = Game();
        var before = game.Carol.Zones.Library.CardsView.ToArray();
        var looks = game.Record<CardRevealedEvent>();
        game.Place(game.Alice, "Precognition");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));

        await game.BeginStepAsync(StepStateType.Upkeep);

        AssertPrivateLook(game, looks, before[..1]);
        Assert.Equal(before.Skip(1).Append(before[0]), game.Carol.Zones.Library.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Saheeli's Silverwing", 2, OpponentWordings.TargetOpponent)]
    public async Task SilverwingLooksWithoutMovingTheThirdSeatsTopCard()
    {
        using var game = Game();
        var before = game.Carol.Zones.Library.CardsView.ToArray();
        var looks = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueTargets([game.Carol]);

        game.Enter(game.Alice, "Saheeli's Silverwing");
        await game.ResolveAsync();

        AssertPrivateLook(game, looks, before[..1]);
        Assert.Equal(before, game.Carol.Zones.Library.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Thoughtpicker Witch", 1, OpponentWordings.TargetOpponent)]
    public async Task ThoughtpickerWitchExilesFromTheThirdSeatsLibrary()
    {
        using var game = Game();
        var before = game.Carol.Zones.Library.CardsView.ToArray();
        var looks = game.Record<CardRevealedEvent>();
        var source = game.Place(game.Alice, "Thoughtpicker Witch");
        var offering = game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueChoice(options => [offering]);
        game.Script(game.Alice).QueueLibraryPick(options => options[1]);

        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), game.Carol));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, offering.Zone);
        AssertPrivateLook(game, looks, before[..2]);
        Assert.Equal(new[] { before[1] }, game.Carol.Zones.Exile.CardsView);
        Assert.Equal(before.Where(card => card != before[1]), game.Carol.Zones.Library.CardsView);
    }

    private static TestGame Game() => new(
        new TestSeat(Deck: ["Island", "Forest", "Plains"]),
        new TestSeat(Deck: ["Swamp", "Island"]),
        new TestSeat(Deck: ["Mountain", "Plains", "Forest", "Island", "Swamp", "Wastes"]));

    private static void AssertPrivateLook(TestGame game, IReadOnlyList<CardRevealedEvent> looks, ICard[] expected)
    {
        Assert.Equal(expected, looks.Select(look => look.Card));
        Assert.All(looks, look =>
        {
            Assert.Same(game.Carol, look.Player);
            Assert.Equal(new[] { game.Alice }, look.Viewers);
        });
        Assert.Equal(new[] { "Swamp", "Island" }, game.Bob.Zones.Library.CardsView.Select(card => card.Name));
    }
}
