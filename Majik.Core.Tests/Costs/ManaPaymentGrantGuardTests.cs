using System.Reflection;
using System.Reflection.Emit;
using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 601.2g, 605.3b. A kind of ability that an effect gives says what a payment can see of it
/// (<see cref="AbilityDef.PaymentSight"/>). The payment search takes one that says nothing as any ability, and under a
/// condition that paying can change it then runs into its limit on a board with many sources.</summary>
[Trait("Category", "Guard")]
public sealed class ManaPaymentGrantGuardTests
{
    // Text only, or bound by the card build: nothing in the record says what the ability does.
    private static readonly string[] SayNothing = ["EntryReplacement", "NamedStatic", "Triggered"];

    [Fact]
    public void EveryKindOfAbilityOutsideTheFramesSaysWhatAPaymentSees() =>
        typeof(AbilityDef).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(AbilityDef)) && !type.IsSubclassOf(typeof(FrameDef)))
            .Where(type => !Says(type)).Select(type => type.Name).Should().BeEquivalentTo(SayNothing,
                "a new kind overrides AbilityDef.PaymentSight, or stands here if nothing in it says what it does");

    // The two places that take a definition's ability and give it: a static ability and a resolving effect.
    [Fact]
    public void EveryKindAnEffectGivesByItsDefinitionSaysWhatAPaymentSees()
    {
        var given = GrantedTypes(typeof(FrameBuildContext), "BuildStatic")
            .Concat(GrantedTypes(typeof(EffectDef.GrantQuotedThisTurn), "CanGive")).Distinct().ToArray();

        given.Should().Contain([typeof(TriggeredAbilityDef), typeof(ActivatedAbilityDef), typeof(TapManaDef),
            typeof(ProtectionGrantDef), typeof(NoMaximumHandSizeDef), typeof(AbilityDef.Keyword)]);
        given.Where(type => !Says(type)).Should().BeEmpty(
            "a kind that is given says what a payment can see of it (AbilityDef.PaymentSight)");
    }

    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static |
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // Check the actual constructor calls, including target-typed new in the factories on GrantedAbility.
    [Fact]
    public void AbilitiesAreGivenOnlyByTheReviewedFactories()
    {
        var constructor = typeof(GrantedAbility).GetConstructors().Single().MetadataToken;
        typeof(GrantedAbility).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            .SelectMany(method => CompiledCode.Instructions(method)
                .Where(instruction => instruction.Op == OpCodes.Newobj && instruction.Token == constructor)
                .Select(_ => method.DeclaringType!))
            .GroupBy(type => type).ToDictionary(group => group.Key, group => group.Count())
            .Should().BeEquivalentTo(new Dictionary<Type, int>
            {
                [typeof(GrantedAbility)] = 13,
                [typeof(EffectDef.GrantQuotedThisTurn)] = 1,
                [typeof(FrameBuildContext)] = 2,
                [typeof(StaticActivatedAbilityGrant)] = 1,
                [typeof(StaticTapManaGrant)] = 1,
            });
    }

    // A filter for "no abilities" would see protection too. Revisit PaymentSight.Nothing and SeenChanges
    // before allowing such a read to reach a cost, including through a power or toughness calculation.
    [Fact]
    public void OnlyKeywordFiltersReadAbilitiesDirectly()
    {
        var reads = typeof(ObjectCharacteristics).GetProperty(nameof(ObjectCharacteristics.Abilities))!.GetMethod!;
        var keyword = typeof(ObjectCharacteristics).GetMethod(nameof(ObjectCharacteristics.HasKeyword))!;
        typeof(ObjectFilter).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(ObjectFilter)))
            .Where(type => type.GetMethods(Declared).Any(method => CompiledCode.Instructions(method)
                .Any(i => (i.Op == OpCodes.Call || i.Op == OpCodes.Callvirt)
                    && (i.Token == reads.MetadataToken || i.Token == keyword.MetadataToken))))
            .Should().BeEquivalentTo([typeof(ObjectFilter.WithKeyword)]);
    }

    private static bool Says(Type kind) => kind.GetProperty(nameof(AbilityDef.PaymentSight),
        BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType != typeof(AbilityDef);

    private static IEnumerable<Type> GrantedTypes(Type owner, string name)
    {
        var method = owner.GetMethod(name, Declared);
        method.Should().NotBeNull();
        return CompiledCode.Instructions(method!)
            .Where(i => i.Op == OpCodes.Isinst)
            .Select(i => owner.Module.ResolveType(i.Token))
            .Where(type => type.IsSubclassOf(typeof(AbilityDef)));
    }
}
