using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ModalLibraryMovementInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Swirling Torrent", 2)]
    [InlineData("Swirling Torrent", 4)]
    public async Task BothModesCanNameTheSameCreature(string card, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var owner = game.Players[^1];
        var creature = ScenarioKit.Steal(game, owner, you, "Grizzly Bears");
        var spell = game.Place(you, card, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "5U");
        game.Script(you).QueueModes([1, 0]);
        game.Script(you).QueueTargets([creature]);
        game.Script(you).QueueTargets([creature]);

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        // CR 608.2c, 400.7: the first mode moves the creature to its owner's library.
        // The second mode cannot find the old battlefield object.
        Assert.Same(creature, owner.Zones.Library.GetCards().First());
        Assert.Empty(owner.Zones.Hand.GetCards());
        Assert.Empty(you.Zones.Library.GetCards());
    }
}
