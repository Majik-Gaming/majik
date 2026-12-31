using System.Reflection;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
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

    [Fact]
    public void EveryInstructionWithAChildChecksItForWatchedActions()
    {
        var holders = typeof(EffectDef).Assembly.GetTypes().Where(static type => !type.IsAbstract
            && type.IsSubclassOf(typeof(EffectDef)) && type.GetProperties(Instance).Any(static property =>
                property.GetMethod!.GetBaseDefinition().DeclaringType != typeof(EffectDef)
                && (IsInstruction(property.PropertyType)
                    || property.PropertyType.IsGenericType && property.PropertyType.GetGenericArguments().Any(IsInstruction))));

        var silent = holders.Where(static type =>
            type.GetMethod(nameof(EffectDef.CausesWatchedAction), Instance)!.DeclaringType == typeof(EffectDef));
        Assert.True(!silent.Any(), string.Join(", ", silent.Select(static type => type.Name)));
    }

    [Fact]
    public void ARevealCanRepeatTheWatchedActionBeforeItChecksTheTopCard()
    {
        var trigger = new TriggerDef.ActionCompleted(WatchedAction.Surveil);
        var reveal = new EffectDef.RevealTopIf(ObjectFilter.Any, new EffectDef.GainLife(QuantityDef.Of(1)));
        Assert.False(reveal.CausesWatchedAction(trigger));
        Assert.True((reveal with { Before = new EffectDef.LibraryLook(LibraryOperation.Surveil, QuantityDef.Of(1)) })
            .CausesWatchedAction(trigger));
    }

    // Abstract slots can hold any matching instruction. A concrete leaf such as Draw cannot cause a watched action.
    private static bool IsInstruction(Type type) => type == typeof(ModeDef) || type == typeof(TriggeredAbilityDef)
        || type == typeof(WatchDeathsThisTurn) || type.IsAssignableTo(typeof(EffectDef))
            && (type.IsAbstract || type.GetMethod(nameof(EffectDef.CausesWatchedAction), Instance)!.DeclaringType != typeof(EffectDef));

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
