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
        effect is EffectDef.ModifyPt or EffectDef.GrantKeywords
            or EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] };

    internal override bool Matches(EffectDef effect) => TurnChangeRows.Of(effect) is { } change && Holds(change);

    protected abstract bool Holds(TurnChange change);

    internal override bool Joins(EffectDef effect) => false;

    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (TurnChangeRows.Of(effect)!.Who is not Affected.TriggeringPermanent { PrintedReference: { } words })
            return renderer.Render(NodeKind.Effect, effect);
        // The pronoun family writes "it"; the noun is this row's to write.
        var printed = renderer.Render(NodeKind.Effect, About(effect, new Affected.TriggeringPermanent()));
        return words + printed["it".Length..];
    }

    internal override string OptionalWords(string words) => Have + words.Replace(" gets ", " get ", StringComparison.Ordinal)
        .Replace(" gains ", " gain ", StringComparison.Ordinal);

    protected static EffectDef About(EffectDef effect, Affected who) => effect switch
    {
        EffectDef.ModifyPt pump => new EffectDef.ModifyPt(who, pump.Power, pump.Toughness, pump.Duration),
        EffectDef.GrantKeywords grant => new EffectDef.GrantKeywords(who, grant.Keywords, grant.Duration),
        EffectDef.Sequence sequence => new EffectDef.Sequence(Seq.Of([.. sequence.Steps.Select(step => About(step, who))])),
        _ => throw new InvalidOperationException($"{effect} is not a change of this turn."),
    };
}
