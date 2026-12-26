using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OrdinalCombatRestrictionInAGameTests
{
    [Theory]
    [InlineData("Razzle-Dazzler", 2, 2)]
    [InlineData("Razzle-Dazzler", 4, 2)]
    [InlineData("Incursion Specialist", 2, 0)]
    [InlineData("Incursion Specialist", 4, 0)]
    public async Task OnlyTheSecondSpellGrantsBothPartsOfTheAbility(string name, int seats, int counters)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var caster = game.Alice;
        var foe = game.Bob;
        game.SetTurn(caster);
        var source = (Permanent)game.Place(caster, name);
        var blocker = (Permanent)game.Place(foe, "Grizzly Bears");
        game.Place(caster, "Hardened Scales");
        game.Place(foe, "Forest", ZoneType.Library);

        await CastFog(game, foe);
        await CastFog(game, foe);
        await CastFog(game, caster);
        Check(0, 1, canBlock: true);

        await CastFog(game, caster);
        Check(counters, 3, canBlock: false);

        await CastFog(game, caster);
        Check(counters, 3, canBlock: false);

        await game.RunTurnAsync(foe, turn: 2);
        game.SetTurn(foe, turn: 2);
        Check(counters, 1 + counters, canBlock: true);
        await CastFog(game, caster);
        Check(counters, 1 + counters, canBlock: true);
        await CastFog(game, caster);
        Check(counters * 2, 3 + counters, canBlock: false);

        void Check(int expectedCounters, int power, bool canBlock)
        {
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(expectedCounters);
            source.GetEffectivePower().Should().Be(power);
            BlockLegality.CanBlock(blocker, source, out _, game.Services.Effects).Should().Be(canBlock);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RazzleDazzlerCountsTheCastBeforeItEntered(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        await CastFog(game, game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Razzle-Dazzler");
        game.Place(game.Alice, "Hardened Scales");
        await CastFog(game, game.Alice);

        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWaitingTriggerDoesNotChangeTheNewObjectAfterABlink(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, "Razzle-Dazzler");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var before = source.Ref;
        game.SetTurn(game.Alice);
        await CastFog(game, game.Alice);
        var fog = game.Place(game.Alice, "Fog", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, fog));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        await CastBlink(game, source);

        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Ref.Should().NotBe(before);
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        BlockLegality.CanBlock(blocker, source, out _, game.Services.Effects).Should().BeTrue();
    }

    private static async Task CastBlink(TestGame game, Permanent source)
    {
        var spell = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, spell, source));
        await game.ResolveAsync();
    }

    private static async Task CastFog(TestGame game, Player caster)
    {
        var fog = game.Place(caster, "Fog", ZoneType.Hand);
        game.AddMana(caster, "G");
        Assert.True(await game.CastAsync(caster, fog));
        await game.ResolveAsync();
    }
}
