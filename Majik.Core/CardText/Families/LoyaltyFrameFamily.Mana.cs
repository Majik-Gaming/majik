using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The two sentences "Add {R} or {G}. [the creature spells you cast this turn can't be countered]". The mana sentence is
/// read here and is no effect of the grammar: in an activated ability that is not a loyalty ability, or in a triggered
/// mana ability, it is a mana ability (CR 605.1), which those frames must not build as one that uses the stack.
/// </summary>
public sealed partial class LoyaltyFrameFamily
{
    [GeneratedRegex(@"\A[Aa]dd \{(?<a>[WUBRG])\} or \{(?<b>[WUBRG])\}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ChosenMana();

    private const string Symbols = "WUBRG";

    private static readonly ManaColor[] Colors =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    /// <summary>The two sentences, one instruction after the other (CR 608.2c). Only these two: any two would guess at
    /// words such as "it" in the second.</summary>
    internal static EffectDef? ReadManaThenUncounterable(IGrammar grammar, Phrase phrase, string words)
    {
        var split = words.IndexOf(". ", StringComparison.Ordinal);
        if (split <= 0 || ChosenMana().Match(words[..split]) is not { Success: true } m) return null;
        ManaColor first = ColorOf(m.Groups["a"].Value), second = ColorOf(m.Groups["b"].Value);
        return first != second
            && ReadEffect(grammar, phrase with { Text = words[(split + 2)..] })
                is EffectDef.SpellsYouCastCannotBeCounteredThisTurn uncounterable
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.AddManaOfChosenColor(Seq.Of(first, second)), uncounterable))
            : null;
    }

    private static ManaColor ColorOf(string symbol) => Colors[Symbols.IndexOf(symbol, StringComparison.Ordinal)];

    private static string RenderMana(EffectDef.AddManaOfChosenColor mana) =>
        "Add " + string.Join(" or ", mana.Colors.Select(c => $"{{{Symbols[Array.IndexOf(Colors, c)]}}}"));
}
