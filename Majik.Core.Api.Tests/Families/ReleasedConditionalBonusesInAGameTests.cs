using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedConditionalBonusesInAGameTests
{
    // CR 611.3a, 704.5g. Losing the third artifact makes existing damage lethal
    // before the pump spell waiting underneath Shatter can resolve.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingMetalcraftAfterBlocksMakesMarkedDamageLethal(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var caster = game.Alice;
        var defender = game.Players[^1];
        var sunchaser = (Creature)game.Place(caster, "Auriok Sunchaser");
        var blocker = (Creature)game.Place(defender, "Giant Spider");
        var third = game.Place(caster, "Sol Ring");
        game.Place(caster, "Ornithopter");
        game.Place(defender, "Darksteel Relic");
        Assert.Equal(1, sunchaser.GetEffectiveToughness());
        game.Place(caster, "Darksteel Relic");
        Assert.Equal(3, sunchaser.GetEffectiveToughness());
        Assert.True(sunchaser.HasEffectiveKeyword("Flying"));

        game.SetTurn(caster, StepStateType.DeclareBlockers);
        LiveAttack.Declare(caster, defender, sunchaser);
        LiveAttack.Block(blocker, sunchaser);
        sunchaser.MarkDamage(2);
        Assert.False(game.CheckStateBasedActions());

        var pump = await ScenarioKit.Cast(game, caster, "Giant Growth", "G", sunchaser);
        await ScenarioKit.Cast(game, defender, "Shatter", "1R", third);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(defender));
        game.CheckStateBasedActions();

        Assert.Equal(ZoneType.Graveyard, third.Zone);
        Assert.Equal(ZoneType.Graveyard, sunchaser.Zone);
        Assert.Equal(ZoneType.Stack, pump.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, pump.Zone);
    }
}
