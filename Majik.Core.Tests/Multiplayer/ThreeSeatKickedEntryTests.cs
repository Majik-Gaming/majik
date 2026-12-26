using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatKickedEntryTests
{
    [Fact]
    [ThreeSeatProof("Ghitu Amplifier", 2, OpponentWordings.AnOpponent)]
    public async Task TheKickedTriggerCanReturnTheThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        var home = game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Grizzly Bears");
        var source = game.Place(game.Alice, "Ghitu Amplifier", ZoneType.Hand);
        var cost = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(source));
        game.AddMana(game.Alice, "{R}{U}{U}{U}{U}");
        game.Script(game.Alice).QueueTargets([second]);

        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(source, [], AdditionalCosts: [cost])));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, home.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
        var asked = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(first, asked.LegalCandidates);
        Assert.Contains(second, asked.LegalCandidates);
        Assert.DoesNotContain(home, asked.LegalCandidates);
    }
}
