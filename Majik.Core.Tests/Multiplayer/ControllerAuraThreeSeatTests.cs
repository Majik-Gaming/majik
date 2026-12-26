using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ControllerAuraThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Iroas's Blessing", 2, OpponentWordings.AnOpponent)]
    public async Task IroasBlessingCanHitEitherOpponentsCreatureOrPlaneswalker()
    {
        using var game = new TestGame(carol: new());
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ownWalker = game.Enter(game.Alice, new Planeswalker("First walker", "{6}", 6));
        var walker = game.Enter(game.Carol!, new Planeswalker("Third walker", "{6}", 6));
        var creature = (Permanent)game.Place(game.Bob, "Siege Mastodon");
        var aura = (Permanent)game.Place(game.Alice, "Iroas's Blessing", ZoneType.Hand);
        game.AddMana(game.Alice, "3R");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        game.Script(game.Alice).QueueTargets([walker]);

        await game.ResolveAsync();

        var offered = game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates;
        Assert.True(offered.ToHashSet().SetEquals([creature, walker]));
        Assert.Equal(2, walker.Loyalty);
        Assert.Equal(6, ownWalker.Loyalty);
        Assert.Equal(0, creature.MarkedDamage);
        Assert.Same(host, aura.AttachedTo);
    }
}
