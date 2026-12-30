using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Damage dealt by the attached creature as the event (CR 120.3, 510.2, 603.2), with the kind of damage and the
/// damaged player as data, and "you may draw, if you do, discard" (CR 118.12).</summary>
public sealed class AttachedDamageTriggersInAGameTests
{
    private const string Pinger = "Prodigal Pyromancer";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Curiosity_DrawsForNoncombatDamageToAnOpponent(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, Pinger);
        var curiosity = (Permanent)game.Place(you, "Curiosity");
        curiosity.AttachTo(host);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;
        game.Script(you).QueueYesNo(true);

        await Ping(game, host, game.Bob);

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(hand + 1, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Curiosity_DeclinedOrDamageToYourselfDrawsNothing(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, Pinger);
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(host);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;

        await Ping(game, host, you);

        Assert.Equal(19, you.LifeTotal);
        Assert.Equal(hand, you.Zones.Hand.Count);

        ((Permanent)host).Untap();
        game.Script(you).QueueYesNo(false);
        await Ping(game, host, game.Bob);
        Assert.Equal(hand, you.Zones.Hand.Count);
    }

    // CR 102.3: a teammate is no opponent, so its damage is no event of the line.
    [Fact]
    public async Task Curiosity_DamageToATeammateIsNoEvent()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat,
            seatTeams: ImmutableDictionary.CreateRange(new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 1, [3] = 1 }));
        var you = game.Alice;
        var host = (Permanent)game.Place(you, Pinger);
        ((Permanent)game.Place(you, "Curiosity")).AttachTo(host);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;

        await Ping(game, host, game.Bob);

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(hand, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task MaskOfMemory_DrawsTwoAndDiscardsOneOrDoesNeither(int seats, bool accepts)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var mask = (Permanent)game.Place(you, "Mask of Memory");
        mask.AttachTo(host);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        var hand = you.Zones.Hand.Count;
        var library = you.Zones.Library.Count;
        game.Script(you).QueueYesNo(accepts);

        await KeywordLines.FightInCurrentTurn(game, you, [host]);

        Assert.Equal(library - (accepts ? 2 : 0), you.Zones.Library.Count);
        Assert.Equal(hand + (accepts ? 1 : 0), you.Zones.Hand.Count);
        Assert.Equal(accepts ? 1 : 0, you.Zones.Graveyard.Count);
    }

    // CR 121.2b: a player who cannot draw both cards cannot choose to, so nothing is discarded either.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MaskOfMemory_UnderADrawLimitNeitherDrawsNorDiscards(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        ((Permanent)game.Place(you, "Mask of Memory")).AttachTo(host);
        game.Place(game.Bob, "Narset, Parter of Veils");
        game.Place(you, "Forest", ZoneType.Hand);
        host.ClearSummoningSickness();
        game.SetTurn(you);
        using (game.Game.EnterScope()) Fx.DrawCardsForTests(you, 1);
        var hand = you.Zones.Hand.Count;
        var library = you.Zones.Library.Count;
        game.Script(you).QueueYesNo(true);

        await KeywordLines.FightInCurrentTurn(game, you, [host]);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal((library, hand, 0), (you.Zones.Library.Count, you.Zones.Hand.Count, you.Zones.Graveyard.Count));
    }

    private static async Task Ping(TestGame game, Permanent pinger, object target)
    {
        var ability = Assert.Single(pinger.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        await game.ResolveAsync();
    }
}
