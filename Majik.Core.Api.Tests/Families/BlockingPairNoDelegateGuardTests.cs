using System.Reflection;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1b: a restriction between an attacker and a blocker is data (<see cref="Layers.RuleChange.ForbidsBlock"/> and an
/// <see cref="Targeting.ObjectFilter"/>), so a simulation copy, a replay and a proof read the same rule. A delegate cannot be
/// copied, saved or compared, which is why the old <c>Func&lt;ICard, bool&gt;</c> forms of these rules were removed: no
/// member that makes, stores or reads a block rule takes or returns one.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingPairNoDelegateGuardTests
{
    private const BindingFlags Everything =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] Owners =
        [typeof(RuleEffects), typeof(ContinuousEffectsService), typeof(BlockLegality), typeof(CombatDeclarationRules), typeof(BlockRequest)];

    private static bool IsDelegate(Type type) =>
        typeof(Delegate).IsAssignableFrom(type) || (type.IsGenericType && type.GetGenericArguments().Any(IsDelegate));

    [Fact]
    public void NoMemberThatMakesStoresOrReadsABlockRuleTakesOrReturnsADelegate()
    {
        var offenders = new List<string>();
        foreach (var owner in Owners)
            foreach (var method in owner.GetMethods(Everything).Cast<MethodBase>().Concat(owner.GetConstructors(Everything)))
            {
                if (!method.Name.Contains("Block", StringComparison.OrdinalIgnoreCase) && !method.Name.StartsWith("PairRule", StringComparison.Ordinal))
                    continue;
                // A tax on a block (CR 509.1d) is a cost, not a restriction between two creatures: its test is a parameter named "taxed".
                var types = method.GetParameters().Where(p => p.Name != "taxed").Select(p => p.ParameterType)
                    .Concat(method is MethodInfo info ? [info.ReturnType] : []);
                if (types.Any(IsDelegate)) offenders.Add($"{owner.Name}.{method.Name}");
            }
        Assert.Empty(offenders);
    }

    [Fact]
    public void TheBindingOfARuleCarriesNoBlockerPredicateAndTheDelegateFormsAreGone()
    {
        var binding = typeof(RuleEffects).Assembly.GetType("Majik.Core.Effects.RuleBinding")!;
        Assert.Null(binding.GetProperty("Blockers", Everything));
        foreach (var property in binding.GetProperties(Everything))
            Assert.False(IsDelegate(property.PropertyType) && property.Name.Contains("Block", StringComparison.OrdinalIgnoreCase), property.Name);
        string[] removed = ["BlockableOnlyBy", "StaticBlockableOnlyBy"];
        foreach (var name in removed)
            Assert.Null(typeof(RuleEffects).GetMethod(name, Everything));
        // Every field that holds a rule's data is a record of data, never a callback.
        foreach (var field in typeof(Layers.RuleChange.ForbidsBlock).GetProperties(Everything))
            Assert.False(IsDelegate(field.PropertyType), field.Name);
    }

    [Fact]
    public void AStaticCombatFrameStoresTheLiveSelectorAndDataRules()
    {
        Assert.All(typeof(RuleEffects.StaticCombatRule).GetProperties(Everything),
            property => Assert.False(IsDelegate(property.PropertyType), property.Name));
    }
}
