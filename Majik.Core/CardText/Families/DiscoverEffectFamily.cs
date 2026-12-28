using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.57. Reads a fixed amount within a host's effect grammar.</summary>
public sealed class DiscoverEffectFamily : INodeFamily<EffectDef.Discover>
{
    private const string Prefix = "discover ";

    public string Id => "effect.discover";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.Discover);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 701.57");

    public EffectDef.Discover? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        // Triggered frames admit this through DiscoverRow. Other ability frames
        // do not inherit the spell effect's grammar.
        if (phrase.Card is { } card && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")) return null;
        return ReadAmount(phrase.Text.AsSpan(Prefix.Length)) is { } amount ? new(new QuantityDef.Fixed(amount)) : null;
    }

    internal static EffectDef.Discover? ReadInstruction(string words) =>
        words.StartsWith(Prefix, StringComparison.Ordinal) && ReadNumber(words.AsSpan(Prefix.Length)) is { } amount
            ? new(new QuantityDef.Fixed(amount)) : null;

    internal static int? ReadAmount(ReadOnlySpan<char> amount) => ReadNumber(amount) is { } number and >= 1 and <= 10
        ? number : null;

    private static int? ReadNumber(ReadOnlySpan<char> digits) =>
        !digits.IsEmpty && (digits.Length == 1 || digits[0] != '0')
            && digits.IndexOfAnyExceptInRange('0', '9') < 0
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    public string Render(EffectDef.Discover node, IRenderer renderer) =>
        node is { Amount.Printed: { } amount, Then: null }
            ? Prefix + amount.ToString(CultureInfo.InvariantCulture)
            : throw new InvalidOperationException("Discover's effect grammar requires a standalone instruction with a printed number.");
}
