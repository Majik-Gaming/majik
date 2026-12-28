using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"You may pay {mana}. If you do, ..." (CR 118.12) behind a line about an opponent, at a table of three
/// (CR 102.2): the third seat is seen as the first opponent is, and the controller is no opponent.</summary>
public sealed class ThreeSeatMayPayTests
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public ThreeSeatMayPayTests()
    {
        foreach (var player in new[] { Alice, Bob, Carol })
            for (var i = 0; i < 5; i++) _game.Place(player, "Island", ZoneType.Library);
    }

    private Permanent Put(Player player, string name) => (Permanent)_game.Place(player, name);

    [Fact]
    [ThreeSeatProof("Mind's Eye", 1, OpponentWordings.AnOpponent)]
    public async Task MindsEye_AsksForEachCardEitherOpponentDraws()
    {
        Put(Alice, "Mind's Eye");
        var lands = new[] { Put(Alice, "Wastes"), Put(Alice, "Wastes"), Put(Alice, "Wastes") };
        for (var i = 0; i < 2; i++) _game.Script(Alice).QueueYesNo(true);
        _game.SetTurn(Alice);
        var before = Alice.Zones.Hand.Count;

        using (_game.Game.EnterScope())
            foreach (var player in new[] { Alice, Bob, Carol }) Fx.DrawCardsForTests(player, 1);
        await _game.ResolveAsync();

        Alice.Zones.Hand.Count.Should().Be(before + 3, "Alice's own draw and one for each opponent's");
        lands.Count(land => land.IsTapped).Should().Be(2);
    }

    [Fact]
    [ThreeSeatProof("Haunted Library", 1, OpponentWordings.AnOpponent)]
    public async Task HauntedLibrary_SeesEitherOpponentsCreatureDie()
    {
        Put(Alice, "Haunted Library");
        Put(Alice, "Wastes");
        Put(Alice, "Wastes");
        var mine = Put(Alice, "Grizzly Bears");
        var theirs = new[] { Put(Bob, "Grizzly Bears"), Put(Carol, "Grizzly Bears") };
        for (var i = 0; i < 2; i++) _game.Script(Alice).QueueYesNo(true);
        _game.SetTurn(Alice);

        foreach (var creature in (Permanent[])[mine, .. theirs])
        {
            using (_game.Game.EnterScope()) _game.Services.Zones.MoveCard(creature, ZoneType.Battlefield, ZoneType.Graveyard);
            await _game.ResolveAsync();
        }

        Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().HaveCount(2, "a Spirit for each opponent's creature");
    }

    [Fact]
    [ThreeSeatProof("Haazda Snare Squad", 1, OpponentWordings.AnOpponent)]
    public async Task HaazdaSnareSquad_CanTapTheThirdSeatsCreature()
    {
        var squad = Put(Alice, "Haazda Snare Squad");
        Put(Alice, "Plains");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Grizzly Bears");
        _game.Script(Alice).QueueTargets([carols]);
        _game.Script(Alice).QueueYesNo(true);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(squad, Bob)]));

        await _game.RunTurnAsync(Alice);

        carols.IsTapped.Should().BeTrue();
        bobs.IsTapped.Should().BeFalse();
    }

    [Fact]
    [ThreeSeatProof("Quiet Contemplation", 1, OpponentWordings.AnOpponent)]
    public async Task QuietContemplationOffersBothOpponentsAndHoldsOnlyTheChosenCreature()
    {
        _game.SetTurn(Alice);
        Put(Alice, "Quiet Contemplation");
        var land = Put(Alice, "Island");
        var mine = Put(Alice, "Grizzly Bears");
        var bobs = Put(Bob, "Grizzly Bears");
        var carols = Put(Carol, "Grizzly Bears");
        _game.Script(Alice).OtherTargets = aim =>
        {
            Assert.Equal(2, aim.LegalCandidates.Count);
            Assert.Contains(bobs, aim.LegalCandidates);
            Assert.Contains(carols, aim.LegalCandidates);
            return [carols];
        };
        _game.Script(Alice).QueueYesNo(true);
        var spell = _game.Place(Alice, "Mox Amber", ZoneType.Hand);
        Assert.True(await _game.CastAsync(Alice, spell));
        await _game.ResolveAsync();

        Assert.True(land.IsTapped);
        Assert.False(mine.IsTapped);
        Assert.False(bobs.IsTapped);
        Assert.True(carols.IsTapped);
        await _game.RunTurnAsync(Carol, 3);
        Assert.True(carols.IsTapped);
        await _game.RunTurnAsync(Carol, 6);
        Assert.False(carols.IsTapped);
    }
}
