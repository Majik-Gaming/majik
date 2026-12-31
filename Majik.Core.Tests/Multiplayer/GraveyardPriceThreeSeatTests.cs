using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GraveyardPriceThreeSeatTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [ThreeSeatProof("Chainweb Aracnir", 2, OpponentWordings.AnOpponent)]
    public async Task EscapedAracnirCanDamageEitherOpponentsFlyer(int seat)
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Chainweb Aracnir", ZoneType.Graveyard);
        var chosen = game.Place(game.Players[seat], "Wind Drake");
        var other = game.Place(game.Players[3 - seat], "Wind Drake");
        game.Script(you).QueueTargets([chosen]);
        var escape = card.PrintedEscape!;
        game.AddMana(you, escape.ManaCost.ToBraceString());
        for (var i = 0; i < escape.ExileCount; i++) game.Place(you, "Forest", ZoneType.Graveyard);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new EscapeAlternativeCost(escape.ManaCost, escape.ExileCount))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, chosen.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.Equal(0, ((Permanent)other).MarkedDamage);
    }

    [Fact]
    [ThreeSeatProof("Rona, Sheoldred's Faithful", 1, OpponentWordings.EachOpponent)]
    public async Task RonaDrainsBothOpponentsAfterComingBack()
    {
        using var game = new TestGame(new(Deck: ["Island"]), carol: new());
        var you = game.Alice;
        game.SetTurn(you);
        var rona = game.Place(you, "Rona, Sheoldred's Faithful", ZoneType.Graveyard);
        game.Place(you, "Island", ZoneType.Hand);
        game.Place(you, "Swamp", ZoneType.Hand);
        game.AddMana(you, rona.ManaCostValue.ToBraceString());
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(rona, [])
        {
            ZonePermissionId = Majik.Core.Rules.PlayPermissions.GraveyardPrintedWayId,
        }));
        await game.ResolveAsync();
        var totals = game.Players.Select(player => player.LifeTotal).ToArray();
        game.AddMana(you, "U");
        Assert.True(await game.CastAsync(you, game.Place(you, "Opt", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(new[] { totals[0], totals[1] - 1, totals[2] - 1 }, game.Players.Select(player => player.LifeTotal));
    }
}
