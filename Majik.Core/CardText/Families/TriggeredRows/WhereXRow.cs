using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[draw X cards and lose X life], where X is [a count]": one value, fixed as the instructions are applied (CR 608.2h) and
/// read by each of them, so a replaced draw does not change the life lost. Two or more instructions, each of "draw X cards",
/// "you lose X life", "each opponent loses X life" and "you gain X life", joined in one sentence (CR 608.2c).
/// A self-attack can instead draw and then optionally put up to X lands in tapped. Both steps use the same value,
/// even when a draw replacement changes the battlefield. The count is one <see cref="CountQuantityFamily"/> writes
/// without "for each".
/// </summary>
internal sealed class WhereXRow : TriggerInstructionRow
{
    private const string WhereX = ", where X is ";

    internal override string Id => "where-x";

    internal override bool Records(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.Instructions };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.WhereX { Then: EffectDef.Instructions bound } x
        && x.Amount is not QuantityDef.Scaled && CountQuantityFamily.IsCounted(x.Amount)
        && bound.Steps.All(BoundXSteps.Counted.JoinsStep)
        && (!bound.Steps.Any(BoundXSteps.IsBoundLandEntry) || DrawThenLand(bound));

    private static bool DrawThenLand(EffectDef.Instructions steps) => steps is
    {
        Steps: [EffectDef.Draw { Count: QuantityDef.X }, var put], Joins: [EffectDef.StepJoin.CommaThen], Subjects.Count: 0,
    } && BoundXSteps.IsBoundLandEntry(put);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.WhereX { Then: EffectDef.Instructions steps } || !DrawThenLand(steps)
        || trigger is TriggerDef.AttacksSelf { While: null } && condition is null;

    /// <summary>Whether the words may bind X: a "where X is" the row's own reader takes.</summary>
    internal static bool MayBindX(string body) => body.Contains(WhereX, StringComparison.Ordinal);

    /// <summary>Whether the frame's X is the row's, and the pair is one of the product's.</summary>
    internal static bool Binds(TriggeredAbilityDef frame) =>
        (frame.Effect is EffectDef.WhereX { Then: EffectDef.Instructions } || CountedAttackPumpRow.PumpOf(frame.Effect) is not null)
        && WatchedEventPartition.Matches(frame);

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
            || OrderedSteps.Read(phrase with { Text = head }, session, BoundXSteps.Counted) is not { } steps) return null;
        var read = new EffectDef.WhereX(amount, steps);
        return Matches(read) ? read : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.WhereX { Then: EffectDef.Instructions bound } x
            && OrderedSteps.Render(bound, renderer, BoundXSteps.Counted) is { } words
                ? words + WhereX + renderer.Render(NodeKind.Quantity, x.Amount) : null;

}
