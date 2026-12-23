using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using FluentAssertions;
using Majik.Core.Effects;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #4131 review B2 / CR 613.4b — an effect that makes a permanent a creature
/// with a set power and toughness sets them in layer 7b, not in the layer that
/// grants the creature type. A layer-4 effect that writes P/T on the creature
/// row loses it when the row is a non-creature row that the service upgrades
/// (Blinkmoth Nexus became a 0/0 and died to CR 704.5f). This scans the IL of
/// every concrete <see cref="ContinuousEffect"/> in Majik.Core whose layer is
/// <see cref="Layer.Type"/> for a write of power or toughness.
/// </summary>
[Trait("Category", "Guard")]
public class TypeLayerSetsNoPowerToughnessGuardTests
{
    private static readonly MethodInfo[] Setters =
    [
        typeof(CreatureCharacteristics).GetProperty(nameof(CreatureCharacteristics.Power))!.SetMethod!,
        typeof(CreatureCharacteristics).GetProperty(nameof(CreatureCharacteristics.Toughness))!.SetMethod!,
    ];

    private static IEnumerable<Type> TypeLayerEffects(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true } && typeof(ContinuousEffect).IsAssignableFrom(t))
            .Where(t =>
            {
                try { return ((ContinuousEffect)RuntimeHelpers.GetUninitializedObject(t)).Layer == Layer.Type; }
                catch { return false; }
            });

    private static List<string?> Offenders(Assembly assembly) =>
        [.. TypeLayerEffects(assembly)
            .Where(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(WritesPowerOrToughness))
            .Select(t => t.FullName)
            .OrderBy(n => n, StringComparer.Ordinal)];

    [Fact]
    public void NoTypeLayerEffect_SetsPowerOrToughness() =>
        Offenders(typeof(ContinuousEffect).Assembly).Should()
            .BeEmpty("a set P/T belongs to layer 7b (CR 613.4b): register a set-base companion");

    /// <summary>The scan proves itself on an effect of this assembly that sets P/T in layer 4 and one that does not. It
    /// needs no count of the engine's classes: they fall to none as factories become data, which can set no P/T (#4589).</summary>
    [Fact]
    public void TheScan_FindsAPlantedOffenderAndNoOther() =>
        Offenders(typeof(SetsPowerInTheTypeLayer).Assembly).Should().Equal(typeof(SetsPowerInTheTypeLayer).FullName);

    private sealed class SetsPowerInTheTypeLayer : ContinuousEffect
    {
        public override Layer Layer => Layer.Type;
        public override bool AppliesTo(Majik.Core.Cards.Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) => chars.Power = 1;
    }

    private sealed class SetsOnlyTypesInTheTypeLayer : ContinuousEffect
    {
        public override Layer Layer => Layer.Type;
        public override bool AppliesTo(Majik.Core.Cards.Creature creature) => false;
        public override void Apply(CreatureCharacteristics chars) => chars.Types.Add(Majik.Core.Cards.Types.CardType.Artifact);
    }

    private static bool WritesPowerOrToughness(MethodInfo m)
    {
        // Instruction by instruction (#4856): never byte by byte.
        foreach (var (code, token) in Majik.TestSupport.CompiledCode.Instructions(m))
        {
            if (code != OpCodes.Call && code != OpCodes.Callvirt) continue;
            try
            {
                var target = m.Module.ResolveMethod(token, m.DeclaringType?.GetGenericArguments(), m.GetGenericArguments());
                if (Setters.Any(s => s.MetadataToken == target?.MetadataToken && s.Module == target.Module)) return true;
            }
            catch (ArgumentException) { }
            catch (BadImageFormatException) { }
        }
        return false;
    }
}
