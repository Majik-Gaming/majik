using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Cards;

public sealed class MurderousRedcapTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PersistReturnsOnceAndItsEntryDealsTheNewPower(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var victim = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Script(game.Alice).QueueTargets([victim]);
        var hits = game.Record<DamageDealtEvent>();
        var redcap = (Permanent)await game.EnterAsync(game.Alice, "Murderous Redcap");
        Assert.True(redcap.HasSubtype(CardSubtype.Goblin) && redcap.HasSubtype(CardSubtype.Assassin));
        Assert.Equal("{2}{B/R}{B/R}", redcap.ManaCost);
        Assert.Equal((2, 2), (redcap.GetEffectivePower(), redcap.GetEffectiveToughness()));
        await game.ResolveAsync();
        Assert.Equal(2, victim.MarkedDamage);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Leave(redcap, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.True(redcap.IsPresentOnBattlefield);
        Assert.Equal(1, redcap.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.All(hits, hit => Assert.Same(redcap, hit.SourceCard));
        game.Leave(redcap, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, redcap.Zone);
        Assert.Equal(2, hits.Count);
    }
}
