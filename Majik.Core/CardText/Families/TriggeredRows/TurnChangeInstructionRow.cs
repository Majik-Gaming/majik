using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A power, toughness or keyword change until end of turn (<see cref="TurnChangeRows"/>, CR 613.1f, 613.4c, 514.2) about
/// something other than the source: the rows differ only in what is changed. The set is fixed as the ability resolves
/// (CR 611.2c). "You may have [it] get or gain ..." is the same change, chosen then (CR 603.5).
/// </summary>
internal abstract class TurnChangeInstructionRow : TriggerInstructionRow
{
    private const string Have = "have ";

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.ModifyPt or EffectDef.GrantKeywords or EffectDef.WhereX { AmountPlacement: not null }
            or EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] }
            or EffectDef.GrantQuotedThisTurn or EffectDef.Sequence { Steps: [.., EffectDef.GrantQuotedThisTurn] };

    // A follow-up with its own pronoun belongs to the joined row, even if both changes affect one target.
    internal override bool Matches(EffectDef effect) =>
        (effect is not EffectDef.Instructions joined || !OrderedSteps.HasPermanentRider(joined))
        && TurnChangeRows.Of(effect) is { } change && Holds(change);

    protected abstract bool Holds(TurnChange change);

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.WhereX bound ? AmountNeeds(bound.Amount) : TriggerOffer.None;

    internal static TriggerOffer AmountNeeds(QuantityDef amount) =>
        amount.ObjectAmountOffer | (CountedSentence.NeedsSource(amount) ? TriggerOffer.Source : TriggerOffer.None);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.WhereX { Amount: QuantityDef.SacrificedPower }
        && (effect is not EffectDef.WhereX { Amount: QuantityDef.Scaled { Inner: QuantityDef.CreaturesBlockingIt count } }
            || trigger is TriggerDef.BlockChange { PerPair: false } block
                && block.Kind == (count.OtherAttackers ? TriggerDef.BlockEventKind.Blocks : TriggerDef.BlockEventKind.BecomesBlocked));

    internal override bool Joins(EffectDef effect) => false;

    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var change = TurnChangeRows.Of(effect, anySlot: true);
        if (change?.Who is not Affected.TriggeringPermanent { PrintedReference: { } words })
            // A quoted ability is read with the duration in front of it (the quote ends the sentence), so it prints there.
            return (change?.Quoted is null ? null : TurnChangeRows.RenderWithLeadingDuration(effect, renderer))
                ?? renderer.Render(NodeKind.Effect, effect);
        // The pronoun family writes "it"; the noun is this row's to write.
        var printed = renderer.Render(NodeKind.Effect, effect.ChangeAbout(new Affected.TriggeringPermanent()));
        return words + printed["it".Length..];
    }

    internal override string OptionalWords(string words) => Have + words.Replace(" gets ", " get ", StringComparison.Ordinal)
        .Replace(" gains ", " gain ", StringComparison.Ordinal);
}
