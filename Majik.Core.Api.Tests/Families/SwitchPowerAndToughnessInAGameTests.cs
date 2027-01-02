using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    internal static bool IsSwitchThenDraw(string printed) =>
        printed == "Switch target creature's power and toughness until end of turn. Draw a card.";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [Trait("ReleaseCohort", "switch-power-and-toughness")]
    public Task TwistedImageSwitchesBeforeDrawingAndRequiresItsTarget(int seats, bool losesTarget) =>
        PlaySwitchThenDraw("Twisted Image", seats, losesTarget);

    internal static async Task PlaySwitchThenDraw(string name, int seats, bool losesTarget)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var target = (Permanent)game.Place(game.Players[^1], "Storm Crow");
        Assert.Equal((1, 2), Pair(target));
        var statsWhenDrawn = new List<(int, int)>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == game.Alice) statsWhenDrawn.Add(Pair(target));
        });
        game.AddMana(game.Alice, name == "Inside Out" ? "1U" : "U");
        Assert.Null(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (losesTarget) ScenarioKit.Leave(game, target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        if (losesTarget)
        {
            Assert.Empty(statsWhenDrawn);
            return;
        }

        Assert.Equal((2, 1), Assert.Single(statsWhenDrawn));
        Assert.Equal((2, 1), Pair(target));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 2, 0));
        Assert.Equal((2, 3), Pair(target));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal((1, 2), Pair(target));
    }

    private static (int Power, int Toughness) Pair(Permanent target) =>
        (target.GetEffectivePower(), target.GetEffectiveToughness());
}
