using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal static class InstructionResultWords
{
    private const string LifeLost = "the life lost this way";
    private const string OpponentsLoseX = "each opponent loses X life";

    internal static bool EndsWithResult(string paragraph) =>
        paragraph.EndsWith("you gain life equal to " + LifeLost + ".", StringComparison.OrdinalIgnoreCase);

    internal static QuantityDef? Read(string head, string words, InstructionResultKind? previous) =>
        head == "you gain" && previous is { } kind && words == Print(kind)
            ? new QuantityDef.PreviousInstructionResult(kind) : null;

    internal static string Print(InstructionResultKind kind) => kind switch
    {
        InstructionResultKind.LifeLost => LifeLost,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    internal static bool IsDevotionLoss(EffectDef effect) => effect is EffectDef.WhereX
    {
        Amount: QuantityDef.DevotionCount,
        Then: EffectDef.LoseLife { Who: LifeLosers.EachOpponent, Amount: QuantityDef.X },
        AmountPlacement: CountedSentence.Placement.DefinedX,
    };

    internal static EffectDef? ReadDevotionLoss(Phrase phrase, IGrammar grammar) =>
        CountedSentence.ReadWhereX(phrase, grammar) is (OpponentsLoseX, QuantityDef.DevotionCount amount)
            ? new EffectDef.WhereX(amount, new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.AnnouncedX))
                { AmountPlacement = CountedSentence.Placement.DefinedX }
            : null;

    internal static string? PrintDevotionLoss(EffectDef effect, IRenderer renderer) =>
        IsDevotionLoss(effect) && effect is EffectDef.WhereX loss
            ? CountedSentence.Insert(OpponentsLoseX, loss.Amount, CountedSentence.Placement.DefinedX, renderer)
            : null;
}
