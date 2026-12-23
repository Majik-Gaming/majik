using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 205.3m, 613.1d: "with all creature types" puts about 300 types on each characteristics row the layers build, and a bot
/// activates such a land often. The rows take that size at once; growing them by doubling costs about 80 KB more for each
/// resolution. The rest of the difference from a land with one creature type is the types themselves.
/// </summary>
[Trait("Category", "Guard")]
public sealed class AllCreatureTypesAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AnAnimationWithEveryCreatureTypeBuildsItsRowsAtTheirSize()
    {
        var every = await BytesPerResolution("Mutavault", "{1}");
        var one = await BytesPerResolution("Mishra's Factory", "{1}");
        output.WriteLine($"every creature type {every:N0}, one creature type {one:N0}");
        Assert.InRange(every - one, 1, 135_000);
    }

    private static async Task<long> BytesPerResolution(string name, string cost)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);
        var animation = land.Abilities.OfType<ActivatedAbility>().First();
        var least = long.MaxValue;
        // The least of several: other tests in the process allocate too, and only ever add.
        for (var i = 0; i < 12; i++)
        {
            game.AddMana(game.Alice, cost);
            Assert.True(await game.ActivateAsync(game.Alice, animation));
            var before = GC.GetAllocatedBytesForCurrentThread();
            var thread = Environment.CurrentManagedThreadId;
            await game.ResolveAsync();
            if (thread == Environment.CurrentManagedThreadId)
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(land.IsEffectivelyCreature());
            game.Services.Effects.ExpireEndOfTurn();
        }
        Assert.NotEqual(long.MaxValue, least);
        return least;
    }
}
