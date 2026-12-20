using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DragonlordAtarkaThreeSeatTests
{
    private const string Atarka = "Dragonlord Atarka";
    private const string Walker = "Chandra, Torch of Defiance";

    [Fact]
    [ThreeSeatProof(Atarka, 2, OpponentWordings.AnOpponent)]
    public async Task DragonlordAtarkaDividesBetweenBothOpponentsAndExcludesItsOwnPermanents()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var yours = game.Place(you, "Colossal Dreadmaw");
        var yourWalker = game.Enter(you, Walker);
        var opposingCreature = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var opposingWalker = (Permanent)game.Enter(game.Carol, Walker);
        var card = game.Place(you, Atarka, ZoneType.Hand);
        game.AddMana(you, "5RG");
        game.Script(you).QueueTargets([opposingCreature, opposingWalker]);
        game.Script(you).QueueDamageDivision(2, 3);
        var hits = game.Record<DamageDealtEvent>();

        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(5, request.MaxTargets);
        Assert.Equal(2, request.LegalCandidates.Count);
        Assert.Contains(opposingCreature, request.LegalCandidates);
        Assert.Contains(opposingWalker, request.LegalCandidates);
        Assert.DoesNotContain(yours, request.LegalCandidates);
        Assert.DoesNotContain(yourWalker, request.LegalCandidates);
        Assert.All(hits, hit => Assert.Same(card, hit.SourceCard));
        Assert.Equal(new[] { (opposingCreature.InstanceId, 2), (opposingWalker.InstanceId, 3) },
            hits.Select(hit => (hit.TargetInstanceId, hit.Amount)));
        Assert.Equal(2, opposingCreature.MarkedDamage);
        Assert.Equal(1, opposingWalker.Counters.Count(CounterType.Loyalty));
    }
}
