using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.CardData;

public class DovinsVetoTests
{
    [Fact]
    public async Task DovinsVeto_RemoveFromStack_VetoedWhenCastUncounterable()
    {
        using var game = new TestGame();
        var opt = game.Place(game.Bob, "Opt", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        (await game.CastAsync(game.Bob, opt)).Should().BeTrue();
        var target = game.Services.Stack.Top!;

        var veto = game.Place(game.Alice, "Dovin's Veto", ZoneType.Hand);
        game.AddMana(game.Alice, "WU");
        (await game.CastAsync(game.Alice, veto, target)).Should().BeTrue();
        var vetoSpell = (Spell)game.Services.Stack.Top!;

        vetoSpell.CannotBeCountered.Should().BeTrue(
            "SpellCastFlow stamps CannotBeCountered for the 'Uncounterable' keyword marker");

        var removed = OracleSpellBinder.RemoveFromStack(game.Services.Stack, vetoSpell);

        removed.Should().BeFalse(
            "CR 701.6b — OracleSpellBinder vetoes counter-attempts against uncounterable spells");
        game.Services.Stack.GetAll().Should().Contain(vetoSpell,
            "Dovin's Veto stays on the stack — it can't be countered");
    }
}
