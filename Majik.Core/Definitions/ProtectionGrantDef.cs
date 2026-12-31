using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>One protection ability added in layer 6 (CR 613.1f, 702.16g).</summary>
public sealed record ProtectionGrantDef : AbilityDef
{
    public ProtectionGrantDef(string text)
        : this(text, ReadQuality(text) ?? throw new ArgumentException("A single protection quality is required.", nameof(text))) { }

    private ProtectionGrantDef(string text, ProtectionQuality quality)
    {
        Text = text;
        Quality = quality;
    }

    public string Text { get; }
    [DefinitionDerived("The constructor parses the single protection quality from Text.")]
    public ProtectionQuality Quality { get; }

    internal static ProtectionGrantDef? Read(string text) => ReadQuality(text) is { } quality ? new(text, quality) : null;

    /// <summary>The words the card view shows for a protection, in the printed spelling.</summary>
    internal static string Marker(string quality) => $"Protection from {quality}";

    // CR 702.16h–j. Each color, all colors and everything are distinct printed forms.
    private static ProtectionQuality? ReadQuality(string text) =>
        !string.IsNullOrWhiteSpace(text) && text == text.Trim() && text.Any(char.IsLetter)
        && ProtectionQuality.ParseOne(text) is { IsKnown: true } quality
        && quality is not ProtectionQuality.Everything && (quality is not ProtectionQuality.AnyColor || text == "each color")
            ? quality : null;
}
