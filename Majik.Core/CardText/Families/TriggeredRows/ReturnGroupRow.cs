using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"return all other nonland permanents to their owners' hands", "return each other creature you control to its
/// owner's hand": the group is picked as the ability resolves and returned at once (CR 400.3, 608.2c, 611.2c).</summary>
internal sealed class ReturnGroupRow : TriggerInstructionRow
{
    private const string Verb = "return ";
    private const string Each = " to its owner's hand";
    private const string All = " to their owners' hands";

    internal override string Id => "return-group";

    // "Other" is measured from the source (CR 113.7a).
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source;

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { Who: Affected.Each group }
        && !ReturnHostRow.IncludesAura(group);

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var suffix = text.EndsWith(All, StringComparison.Ordinal) ? All : Each;
        if (!text.EndsWith(suffix, StringComparison.Ordinal) || text.Length <= Verb.Length + suffix.Length
            || AffectedGroupFamily.ReadInstructionGroup(phrase.Text[Verb.Length..^suffix.Length], phrase.Card) is not { } group
            || group.Distributive != (suffix == Each)) return null;
        return new EffectDef.ReturnToOwnersHand(group);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnToOwnersHand { Who: Affected.Each group }
            && AffectedGroupFamily.PrintInstructionGroup(group) is { } words
                ? Verb + words + (group.Distributive ? Each : All) : null;
}
