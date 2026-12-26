using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[draw X cards and lose X life], where X is [a count]": one value, fixed as the instructions are applied (CR 608.2h) and
/// read by each of them, so a replaced draw does not change the life lost. Two or more instructions, each of "draw X cards",
/// "you lose X life", "each opponent loses X life" and "you gain X life", joined in one sentence (CR 608.2c). The count is
/// one <see cref="CountQuantityFamily"/> writes without "for each".
/// </summary>
internal sealed class WhereXRow : TriggerInstructionRow
{
    private const string WhereX = ", where X is ";

    internal override string Id => "where-x";

    internal override bool Records(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.Instructions };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.Instructions bound } x
        && x.Amount is not QuantityDef.Scaled && CountQuantityFamily.IsCounted(x.Amount) && bound.Steps.All(ReadsX);

    /// <summary>Whether the words may bind X: a "where X is" the row's own reader takes.</summary>
    internal static bool MayBindX(string body) => body.Contains(WhereX, StringComparison.Ordinal);

    /// <summary>Whether the frame's X is the row's, and the pair is one of the product's.</summary>
    internal static bool Binds(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.WhereX { Then: EffectDef.Instructions } && WatchedEventPartition.Matches(frame);

    internal override TriggerOffer Needs(EffectDef effect) =>
        CountedAmountRow.ReadsTheSource(((EffectDef.WhereX)effect).Amount) ? TriggerOffer.Source : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var at = phrase.Text.LastIndexOf(WhereX, StringComparison.Ordinal);
        if (at < 0) return null;
        var head = phrase.Text[..at];
        // The count ends the line, and one sentence holds every instruction it binds.
        if (head.Contains(". ", StringComparison.Ordinal) || head.Contains(WhereX, StringComparison.Ordinal)
            || session.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = phrase.Text[(at + WhereX.Length)..] })
                is not { } amount
            || OrderedSteps.Read(phrase with { Text = head }, session, Steps) is not { } steps) return null;
        var read = new EffectDef.WhereX(amount, steps);
        return Matches(read) ? read : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.WhereX { Then: EffectDef.Instructions bound } x
            && OrderedSteps.Render(bound, renderer, Steps) is { } words
                ? words + WhereX + renderer.Render(NodeKind.Quantity, x.Amount) : null;

    private static readonly IStepReader Steps = new BoundStepReader();

    private static bool ReadsX(EffectDef step) => BoundStepReader.Words(step) is not null;

    // The words of one instruction of the bound X: no other family reads them, so no unbound X is read anywhere.
    private sealed class BoundStepReader : IStepReader
    {
        private static readonly (string Words, EffectDef Step)[] All =
        [
            ("draw X cards", new EffectDef.Draw(QuantityDef.AnnouncedX)),
            ("you lose X life", new EffectDef.LoseLife(LifeLosers.You, QuantityDef.AnnouncedX)),
            ("each opponent loses X life", new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.AnnouncedX)),
            ("you gain X life", new EffectDef.GainLife(QuantityDef.AnnouncedX)),
        ];

        internal static string? Words(EffectDef step) => All.FirstOrDefault(known => known.Step == step).Words;

        public EffectDef? Read(Phrase words, IGrammar grammar) =>
            All.FirstOrDefault(known => known.Words == words.Text).Step;

        public string? Render(EffectDef step, IRenderer renderer) => Words(step);

        public bool Joins(EffectDef step, IReadOnlyList<TargetSpec> targets) => ReadsX(step);
    }
}
