using Majik.Core.Abilities;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

/// <summary>
/// One printed protection ability from a quality that is no single color (CR 702.16a): a card type, a subtype, snow,
/// a mana value, multicolored. <see cref="ColorProtectionDef"/> is the written form of a color, so each quality has one.
/// A list of qualities is one ability for each (CR 702.16g), and so is "each color" (CR 702.16h). The same ability is installed on a copy.
/// </summary>
public sealed record ProtectionDef : FrameDef
{
    public ProtectionDef(string text)
    {
        if (ProtectionGrantDef.Read(text) is not { Quality: not (ProtectionQuality.OfColor or ProtectionQuality.AnyColor) })
            throw new ArgumentException("A single protection quality other than a color or each color is required.", nameof(text));
        Text = text;
    }

    /// <summary>The quality as printed ("Demons").</summary>
    public string Text { get; }

    internal override void Materialize(FrameBuildContext context) => Install(context, Text);

    // The marker the card view shows keeps the printed spelling; the ability is what the rules ask.
    internal static void Install(FrameBuildContext context, string quality)
    {
        context.AddMarker(new KeywordAbility(ProtectionGrantDef.Marker(quality), context.Card, context.Owner));
        context.Add(new ProtectionAbility(quality));
    }
}
