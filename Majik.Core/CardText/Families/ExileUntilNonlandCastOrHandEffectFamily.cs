using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The whole bounded free-cast instruction, including the hand fallback (CR 608.2c, 608.2g).</summary>
public sealed class ExileUntilNonlandCastOrHandEffectFamily : INodeFamily<EffectDef.ExileUntilNonlandCastOrHand>
{
    private const string Prefix = "exile cards from the top of your library until you exile a nonland card. "
        + "You may cast it without paying its mana cost if that spell's mana value is ";
    private const string Suffix = " or less. If you don't, put that card into your hand";

    public string Id => "effect.exile-until-nonland-cast-or-hand";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ExileUntilNonlandCastOrHand);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 118.9", "CR 406.2", "CR 608.2c", "CR 608.2g");

    public EffectDef.ExileUntilNonlandCastOrHand? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Suffix.Length) return null;
        var number = text[Prefix.Length..^Suffix.Length];
        return (number.Length == 1 || number[0] != '0') && number.All(char.IsAsciiDigit)
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit < int.MaxValue
            ? new(limit) : null;
    }

    public string Render(EffectDef.ExileUntilNonlandCastOrHand node, IRenderer renderer) =>
        Prefix + node.MaximumManaValue.ToString(CultureInfo.InvariantCulture) + Suffix;
}
