using Majik.Core.Abilities;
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
    public void APlayableActivationCheckKeepsTheAllocationBound(string? rider)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Majik.Core.Cards.Permanent)game.Place(game.Alice, "Grizzly Bears");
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
