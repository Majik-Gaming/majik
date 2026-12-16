using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedRestrictionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(Sorcery)]
    [InlineData(Once)]
    [InlineData(YourTurn)]
    [InlineData(YourTurnOnce)]
    [InlineData(SorceryOnce)]
    [InlineData(Once, true)]
    public void APlayableActivationCheckKeepsTheAllocationBound(string? rider, bool borrowed = false)
    {
        using var scene = borrowed ? new Scene(3) : new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(borrowed ? game.Carol : game.Alice, "Grizzly Bears");
        if (borrowed) game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var ability = Install(source, game.Alice, rider is null ? Pump : Line(rider));
        var ctx = game.Context(game.Alice);
        Assert.True(ActivationLegality.Check(ability, game.Alice, ctx).IsValid);
        const int checks = 4096;
        var best = long.MaxValue;
        for (var pass = 0; pass < 5; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < checks; i++) _ = ActivationLegality.Check(ability, game.Alice, ctx);
            var perCheck = (GC.GetAllocatedBytesForCurrentThread() - before) / checks;
            best = Math.Min(best, perCheck);
        }
        output.WriteLine($"{rider ?? "unrestricted"}: {best} bytes/check");
        Assert.InRange(best, 0, 168);
    }
}
