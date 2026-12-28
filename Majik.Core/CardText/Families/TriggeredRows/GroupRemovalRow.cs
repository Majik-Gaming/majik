using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Destroy or exile a group using the spell reader. No targets are chosen. The filter reads the battlefield once as the
/// trigger resolves (CR 608.2h, 702.26b), and the group moves simultaneously (CR 603.10a, 701.8, 701.13).
/// "Other" excludes only the source object (CR 400.7, 113.7a).
/// </summary>
internal sealed class GroupRemovalRow : TriggerInstructionRow
{
    // Keep the existing partition id for the type-only groups this row replaces.
    internal override string Id => "destroy-kinds";

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.Destroy { Who: Affected.Each }
            or EffectDef.Exile { Who: Affected.Each, ForLinked: false, MayExileSecondInOwnMain: false };

    internal override bool Matches(EffectDef effect) => Records(effect)
        && GroupRemovalFamily.PrintRemoval(effect) is { } words && GroupRemovalFamily.ReadRemoval(words) == effect;

    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) => condition is null;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.Removes?.ManaValue?.Value == QuantityDef.AnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text;
        if (!words.StartsWith("destroy ", StringComparison.Ordinal) && !words.StartsWith("exile ", StringComparison.Ordinal))
            return null;
        return GroupRemovalFamily.ReadRemoval(SliceInfo.Sentence(words) + ".");
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        GroupRemovalFamily.PrintRemoval(effect) is { } words ? SliceInfo.Lower(words[..^1]) : null;
}
