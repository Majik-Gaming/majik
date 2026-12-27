using System.Reflection;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>An instruction or number that holds another one says which amount of the triggering event it reads (CR 603.2,
/// 608.2h). One that says nothing is given no amount and silently uses 0.</summary>
[Trait("Category", "Guard")]
public sealed class EventAmountNeedsGuardTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // It refuses such an instruction as it is built: its delayed ability has a firing of its own.
    private static readonly Type[] Refusing = [typeof(EffectDef.AtNextMainPhase)];

    [Fact]
    public void EveryHolderOfANumberOrAnInstructionForwardsItsEventAmount()
    {
        var holders = typeof(EffectDef).Assembly.GetTypes().Where(static type => !type.IsAbstract
            && (type.IsSubclassOf(typeof(EffectDef)) || type.IsSubclassOf(typeof(QuantityDef))) && Holds(type)).ToArray();

        Assert.Contains(typeof(EffectDef.GainLife), holders);
        Assert.Contains(typeof(EffectDef.Together), holders);
        Assert.Contains(typeof(EffectDef.Modal), holders);
        Assert.Contains(typeof(QuantityDef.Scaled), holders);
        var silent = holders.Except(Refusing).Where(static type => !Forwards(type)).Select(static type => type.Name).ToArray();
        Assert.True(silent.Length == 0, string.Join(", ", silent));
    }

    [Fact]
    public void ADelayedInstructionRefusesAnAmountItsFiringCannotCarry() => Assert.Throws<ArgumentException>(() =>
        new EffectDef.AtNextMainPhase(new EffectDef.GainLife(new QuantityDef.TriggeringCastManaSpent())));

    // A view of the part that the base declares is no part of its own.
    private static bool Holds(Type type) => type.GetProperties(Instance).Any(static property =>
        !IsBase(property.GetMethod!.GetBaseDefinition().DeclaringType)
        && (IsPart(property.PropertyType)
            || property.PropertyType is { IsGenericType: true } list && list.GetGenericArguments().Any(IsPart)));

    private static bool IsPart(Type type) => type == typeof(QuantityDef) || type == typeof(ModeDef)
        || type.IsAssignableTo(typeof(EffectDef));

    private static bool Forwards(Type type)
    {
        var name = type.IsSubclassOf(typeof(EffectDef)) ? nameof(EffectDef.EventAmountNeeds) : nameof(QuantityDef.EventAmountOffer);
        return !IsBase(type.GetProperty(name, Instance)!.GetMethod!.DeclaringType);
    }

    private static bool IsBase(Type? type) => type == typeof(EffectDef) || type == typeof(QuantityDef);
}
