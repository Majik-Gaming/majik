using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the optional return before exiling all graveyards (CR 608.2b, 608.2c).</summary>
internal static class GraveyardReturnThenExileGame
{
    internal static bool Reads(string words) => words.TrimEnd('.') ==
        "Return up to one target historic card from your graveyard to your hand, then exile all graveyards";

    internal static async Task Play(TestGame game, Player you, Permanent source, SimpleActivationGame payment,
        ActivatedAbility ability, bool choose, bool remove)
    {
        var (returned, rest) = FillGraveyards(game, you);
        Assert.True(await payment.ActivateAsync(ability, queueTargets: () =>
            game.Script(you).QueueTargets(choose ? [returned] : [])));
        payment.CheckPaid();
        var offered = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal((0, 1), (offered.MinTargets, offered.MaxTargets));
        Assert.Same(returned, Assert.Single(offered.LegalCandidates));
        if (remove) game.Services.Zones.MoveCard(returned, ZoneType.Graveyard, ZoneType.Exile);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(choose && !remove ? ZoneType.Hand : ZoneType.Exile, returned.Zone);
        Assert.All(rest, card => Assert.Equal(remove ? ZoneType.Graveyard : ZoneType.Exile, card.Zone));
        if (choose && !remove) Assert.Same(returned, moves.First(move => move.FromZone == ZoneType.Graveyard).Card);
        if (remove) Assert.DoesNotContain(moves, move => move.FromZone == ZoneType.Graveyard);
    }

    private static (Card Return, Card[] OtherCards) FillGraveyards(TestGame game, Player you)
    {
        var returned = game.Place(you, "Sol Ring", ZoneType.Graveyard);
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        var opposing = game.Players.Where(seat => seat != you)
            .Select(seat => game.Place(seat, "Sol Ring", ZoneType.Graveyard));
        return (returned, [land, .. opposing]);
    }
}
