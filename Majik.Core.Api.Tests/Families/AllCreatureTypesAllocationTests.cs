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
    public void AnAnimationWithEveryCreatureTypeBuildsItsRowsAtTheirSize()
    {
        using var full = new TestGame();
        using var plain = new TestGame();
        var everyType = (Permanent)full.Place(full.Alice, "Mutavault");
        var oneType = (Permanent)plain.Place(plain.Alice, "Mishra's Factory");
        var allTypesAnimation = everyType.Abilities.OfType<ActivatedAbility>().First();
        var oneTypeAnimation = oneType.Abilities.OfType<ActivatedAbility>().First();

        var (one, every) = AllocationMeasurement.MinimumPairedBytes(
            () => Resolve(plain), () => Resolve(full),
            beforeEachPass: () =>
            {
                Prepare(plain, oneTypeAnimation);
                Prepare(full, allTypesAnimation);
            });

        Assert.True(everyType.IsEffectivelyCreature());
        Assert.True(oneType.IsEffectivelyCreature());
        output.WriteLine($"every creature type {every:N0}, one creature type {one:N0}");
        Assert.InRange(every - one, 1, 135_000);

        static void Prepare(TestGame game, ActivatedAbility animation)
        {
            game.Services.Effects.ExpireEndOfTurn();
            game.AddMana(game.Alice, "{1}");
            Assert.True(new ValueTask<bool>(game.ActivateAsync(game.Alice, animation)).Sync());
        }

        static void Resolve(TestGame game)
        {
            var resolution = game.ResolveAsync();
            if (!resolution.IsCompleted) throw new InvalidOperationException("Animation suspended during an allocation sample.");
            resolution.Sync();
        }
    }
}
