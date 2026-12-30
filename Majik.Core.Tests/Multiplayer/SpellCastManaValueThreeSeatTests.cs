using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Cast triggers with a mana value at three seats (CR 102.2, 603.2): "each opponent" reaches both, and "an
/// opponent casts" hears either.</summary>
public sealed class SpellCastManaValueThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Angry Rabble", 2, OpponentWordings.EachOpponent, 1)]
    [ThreeSeatCase("Enraged Flamecaster", 2, OpponentWordings.EachOpponent, 2)]
    public async Task ABigSpellOfYoursDamagesBothOpponents(string name, int damage)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, name);
        var spell = game.Place(game.Alice, "Air Elemental", ZoneType.Hand);
        game.AddMana(game.Alice, "3UU");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(20 - damage, game.Bob.LifeTotal);
        Assert.Equal(20 - damage, game.Carol!.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Solarium Sentry", 1, OpponentWordings.AnOpponent)]
    public async Task ASmallSpellOfEitherOpponentGainsLife(string name)
    {
        foreach (var third in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var caster = third ? game.Carol! : game.Bob;
            game.Place(game.Alice, name);
            game.SetTurn(caster);
            var spell = game.Place(caster, "Grizzly Bears", ZoneType.Hand);
            game.AddMana(caster, "1G");

            Assert.True(await game.CastAsync(caster, spell));
            await game.ResolveAsync();

            Assert.Equal(22, game.Alice.LifeTotal);
        }
    }
}
