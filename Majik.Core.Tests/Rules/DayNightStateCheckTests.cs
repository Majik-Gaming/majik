using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class DayNightStateCheckTests
{
    private const string Wolf = "Graveyard Trespasser";

    [Fact]
    public async Task TheFirstDayboundPermanentEstablishesDayAndTheLastLeavingKeepsIt()
    {
        using var game = new TestGame();
        Assert.True(game.Game.DayNight.IsNeither);
        var wolf = await game.EnterAsync(game.Alice, Wolf);
        await game.ResolveAsync();
        Assert.True(game.Game.DayNight.IsDay);

        game.Services.Zones.MoveCard(wolf, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.True(game.Game.DayNight.IsDay);
    }

    // CR 702.145d,g. It becomes night only when no player has a daybound permanent, wherever the nightbound one sits.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADayboundPermanentComesBeforeANightboundOneOfAnEarlierSeat(bool withDaybound)
    {
        using var game = new TestGame(carol: new(), dave: new());
        PlaceWith(game.Alice, DayboundNightbound.NightboundKeyword);
        if (withDaybound) PlaceWith(game.Carol, DayboundNightbound.DayboundKeyword);

        await game.ResolveAsync();

        Assert.Equal(withDaybound ? DayNightDesignation.Day : DayNightDesignation.Night, game.Game.DayNight.Designation);

        void PlaceWith(Player player, string keyword)
        {
            var creature = new Creature("Werewolf", "{1}{G}", 2, 2);
            creature.AddAbility(new KeywordAbility(keyword, creature, player));
            game.Place(player, creature);
        }
    }

    [Fact]
    public async Task NightTurnsTheEligiblePermanentsInTurnOrderThenAnnouncesTheDesignation()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Bob);
        var alice = (Permanent)await game.EnterAsync(game.Alice, Wolf);
        var bob = (Permanent)await game.EnterAsync(game.Bob, Wolf);
        var phased = (Permanent)await game.EnterAsync(game.Bob, Wolf);
        PhaseGroups.Apply([phased], []);
        var silenced = (Permanent)await game.EnterAsync(game.Carol, Wolf);
        var silence = AbilityEffects.LoseAll(silenced);
        game.Services.Effects.Register(silence);
        var carol = (Permanent)await game.EnterAsync(game.Carol, Wolf);
        var copy = (Permanent)await game.EnterAsync(game.Carol, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, alice);
        Assert.True(copy.HasEffectiveKeyword("Daybound"));

        var events = new List<GameEvent>();
        var boardsAtNotification = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentFaceChanged>(e =>
        {
            events.Add(e);
            boardsAtNotification.Add(bob.MdfcState!.IsBackFace && carol.MdfcState!.IsBackFace && alice.MdfcState!.IsBackFace);
        });
        game.Services.EventBus.Subscribe<DayNightChangedEvent>(events.Add);

        game.Game.DayNight.BecomeNight();
        await game.ResolveAsync();

        Assert.Collection(events, e => Assert.Same(bob, Assert.IsType<PermanentFaceChanged>(e).Permanent),
            e => Assert.Same(carol, Assert.IsType<PermanentFaceChanged>(e).Permanent),
            e => Assert.Same(alice, Assert.IsType<PermanentFaceChanged>(e).Permanent),
            e => Assert.IsType<DayNightChangedEvent>(e));
        Assert.All(boardsAtNotification, observed => Assert.True(observed));
        Assert.False(phased.MdfcState!.IsBackFace);
        Assert.False(silenced.MdfcState!.IsBackFace);
        Assert.Null(copy.MdfcState);

        // CR 702.145c. Restoring daybound after the designation changed still turns the permanent.
        game.Services.Effects.Unregister(silence);
        await game.ResolveAsync();
        Assert.Same(silenced, Assert.IsType<PermanentFaceChanged>(events[^1]).Permanent);
    }
}
