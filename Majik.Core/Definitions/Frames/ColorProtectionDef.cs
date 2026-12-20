using Majik.Core.Abilities;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>Protection from one printed color (CR 702.16). The same protection ability is installed on a copy.</summary>
public sealed record ColorProtectionDef : FrameDef
{
    public ColorProtectionDef(ManaColor color)
    {
        if (color is not (ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green))
            throw new ArgumentOutOfRangeException(nameof(color));
        Color = color;
    }

    public ManaColor Color { get; }

    internal override void Materialize(FrameBuildContext context)
    {
        var quality = Color.ToString().ToLowerInvariant();
        context.AddMarker(new KeywordAbility($"Protection from {quality}", context.Card, context.Owner));
        context.Add(new ProtectionAbility(quality));
    }
}
