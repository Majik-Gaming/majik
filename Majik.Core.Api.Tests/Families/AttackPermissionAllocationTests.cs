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

        Func<Permanent, bool> readKeyword = CombatAbilities.HasDefender;
        Func<Permanent, bool> readDeclaration = wall => BlockLegality.DefenderStopsAttack(wall, effects);
        Func<Permanent, bool> readPermission = effects.CanIgnoreDefender;
        var keywordCount = 0;
        var declarationCount = 0;
        var (keywordSamples, declarationSamples) = AllocationMeasurement.MeasurePairedBytes(
            () => keywordCount = Count(readKeyword),
            () => declarationCount = Count(readDeclaration));
        var keyword = keywordSamples.ForGrowthBaseline("Reading the keyword.");
        var declaration = declarationSamples.AtMost(keyword, "Reading the declaration against reading the keyword.");
        var permittedCount = 0;
        var permission = AllocationMeasurement.MeasureBytes(() => permittedCount = Count(readPermission)).AtMost(0);

        Assert.Equal(64, keywordCount);
        Assert.Equal(64 - permissions, declarationCount);
        Assert.Equal(permissions, permittedCount);
        output.WriteLine($"{permissions} permissions, 4,096 reads: keyword {keyword} B, permission {permission} B, declaration {declaration} B");

        int Count(Func<Permanent, bool> read)
        {
            var count = 0;
            for (var pass = 0; pass < 64; pass++)
            {
                count = 0;
                foreach (var wall in walls)
                    if (read(wall)) count++;
            }
            return count;
        }
    }
}
