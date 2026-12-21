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
        // The shared ability readers also ask for effect nodes. Admit spell
        // syntax here while the activated and triggered Discover hosts await proof.
        if (phrase.Card is { } card && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")) return null;
        return ReadAmount(phrase.Text.AsSpan(Prefix.Length)) is { } amount
            ? new(new QuantityDef.Fixed(amount)) : null;
    }

    internal static int? ReadAmount(ReadOnlySpan<char> amount) => amount.SequenceEqual("10") ? 10
        : amount.Length == 1 && amount[0] is >= '1' and <= '9' ? amount[0] - '0' : null;

    public string Render(EffectDef.Discover node, IRenderer renderer) =>
        node is { Amount.Printed: { } amount, Then: null }
            ? Prefix + amount.ToString(CultureInfo.InvariantCulture)
            : throw new InvalidOperationException("Discover's effect grammar requires a standalone instruction with a printed number.");
}
