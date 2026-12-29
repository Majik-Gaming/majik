using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "R")]
public class ThermoAlchemistTests
{
    [Theory]
    [InlineData("Shock", "R", false, true)]
    [InlineData("Lava Spike", "R", false, true)]
    [InlineData("Ornithopter", "", false, false)]
    [InlineData("Grizzly Bears", "1G", false, false)]
    [InlineData("Shock", "R", true, false)]
    public async Task TapHurtsEachOpponentAndTheControllersInstantOrSorceryUntaps(string spellName, string mana,
        bool opponent, bool untaps)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var alchemist = (Permanent)game.Place(game.Alice, "Thermo-Alchemist");
        alchemist.ClearSummoningSickness();
        Assert.True(CombatAbilities.HasDefender(alchemist));
        var caster = opponent ? game.Bob : game.Alice;
        game.SetTurn(caster);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(alchemist.Abilities.OfType<ActivatedAbility>())));
        Assert.True(alchemist.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), seat => Assert.Equal(19, seat.LifeTotal));

        var spell = game.Place(caster, spellName, ZoneType.Hand);
        if (mana.Length > 0) game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, spellName is "Shock" or "Lava Spike" ? [game.Carol] : []));
        await game.ResolveAsync();
        Assert.Equal(!untaps, alchemist.IsTapped);
    }
}
