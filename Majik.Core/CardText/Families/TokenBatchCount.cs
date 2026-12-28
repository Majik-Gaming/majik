using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The X in a token batch is either announced for this instruction or fixed by its printed amount
/// at resolution (CR 107.3a, 107.3c, 107.3m, 608.2h, 701.7a).</summary>
internal static class TokenBatchCount
{
    internal const string WhereX = ", where X is ";

    internal static bool Starts(string text) => text.StartsWith("create X ", StringComparison.Ordinal)
        || text.StartsWith("Create X ", StringComparison.Ordinal);

    internal static QuantityDef? Read(ref string text, Phrase phrase, IGrammar grammar)
    {
        if (!phrase.ReadsTokenBatchAmount || !Starts(text)) return null;
        var at = text.LastIndexOf(WhereX, StringComparison.Ordinal);
        if (at < 0) return QuantityDef.AnnouncedX;
        if (grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = text[(at + WhereX.Length)..] })
            is not { } count || CountedWords(count) is null) return null;
        text = text[..at];
        return count;
    }

    internal static string? CountedWords(QuantityDef count) =>
        CountQuantityFamily.CountedWords(count);

    internal static bool IsVariable(QuantityDef count) => count is QuantityDef.X || CountedWords(count) is not null;

    internal static bool IsVariableCreation(EffectDef effect) => effect switch
    {
        EffectDef.CreateCreatureTokens { OpponentWording: null, EachPlayer: false, TappedAndAttacking: false } tokens =>
            IsVariable(tokens.Count),
        EffectDef.CreatePredefinedTokens { Creator: null, Investigate: false } tokens => IsVariable(tokens.Count),
        _ => false,
    };
}
