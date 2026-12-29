using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CascadeGrantThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Abaddon the Despoiler", 2, OpponentWordings.AnOpponent)]
    public async Task AbaddonCountsLifeLostByBothOtherSeatsBeforeItArrived()
    {
        using var game = new TestGame(carol: new());
        var caster = game.Carol;
        game.SetTurn(caster);
        foreach (var opponent in new[] { game.Alice, game.Bob })
        {
            var shock = game.Place(caster, "Shock", ZoneType.Hand);
            game.AddMana(caster, "R");
            Assert.True(await game.CastAsync(caster, shock, opponent));
            await game.ResolveAsync();
            Assert.Equal(18, opponent.LifeTotal);
        }

        game.Place(caster, "Abaddon the Despoiler");
        var hit = game.Place(caster, "Grizzly Bears", ZoneType.Library);
        var spell = game.Place(caster, "Hill Giant", ZoneType.Hand);
        game.Script(caster).QueueYesNo(true);
        game.AddMana(caster, "3R");
        var casts = game.Record<SpellCastEvent>();
        Assert.True(await game.CastAsync(caster, spell));
        await game.ResolveAsync();

        Assert.Equal(new[] { spell, hit }, casts.Select(cast => cast.Spell.Card));
        Assert.Equal(ZoneType.Battlefield, hit.Zone);
    }
}
