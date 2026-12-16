using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackPermissionAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(64)]
    public void ThePermissionAddsNoAllocationsToTheDeclarationQuestion(int permissions)
    {
        using var game = new TestGame();
        var walls = Enumerable.Range(0, 64).Select(_ => (Permanent)game.Place(game.Alice, "Wall of Stone")).ToArray();
        var effects = game.Services.Effects;
        foreach (var wall in walls.Take(permissions)) effects.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall));
        foreach (var wall in walls)
        {
            Assert.Same(effects, wall.ActiveEffects);
            _ = effects.Compute(wall);
        }

        long WarmBytes(Func<Permanent, bool> read, int expected)
        {
            int Count()
            {
                var count = 0;
                foreach (var wall in walls)
                    if (read(wall)) count++;
                return count;
            }

            for (var i = 0; i < 512; i++) _ = Count();
            var least = long.MaxValue;
            var result = 0;
            for (var pass = 0; pass < 5; pass++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 512; i++) result = Count();
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.Equal(expected, result);
            return least;
        }

        var keyword = WarmBytes(CombatAbilities.HasDefender, 64);
        var permission = WarmBytes(effects.CanIgnoreDefender, permissions);
        var declaration = WarmBytes(wall => BlockLegality.DefenderStopsAttack(wall, effects), 64 - permissions);
        output.WriteLine($"{permissions} permissions, 32,768 reads: keyword {keyword} B, permission {permission} B, declaration {declaration} B");
        Assert.Equal(0, permission);
        Assert.Equal(keyword, declaration);
    }
}
