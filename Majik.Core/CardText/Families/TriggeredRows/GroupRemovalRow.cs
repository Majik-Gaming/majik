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
        && (effect is EffectDef.Exile { Who: Affected.Each group, UntilSourceLeaves: not null }
            ? AffectedGroupFamily.PrintSweepGroup(group) is not null
            : GroupRemovalFamily.PrintRemoval(effect) is { } words && GroupRemovalFamily.ReadRemoval(words) == effect);

    internal override bool Joins(EffectDef effect) => false;

    // CR 107.3m: only an event that supplies the spell's announced X can read this bound.
    internal static bool MayBindX(string body) => body.Contains(" with mana value X or ", StringComparison.Ordinal);

    internal static bool BindsAnnouncedX(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.Destroy or EffectDef.Exile && ReadsAnnouncedX(frame.Effect) && WatchedEventPartition.Matches(frame);

    internal override TriggerOffer Needs(EffectDef effect) =>
        ReadsAnnouncedX(effect) ? TriggerOffer.AnnouncedX : TriggerOffer.None;

    private static bool ReadsAnnouncedX(EffectDef effect) => effect.Removes?.ManaValue?.Value == QuantityDef.AnnouncedX;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text;
        if (!words.StartsWith("destroy all ", StringComparison.Ordinal) && !words.StartsWith("destroy each ", StringComparison.Ordinal)
            && !words.StartsWith("exile all ", StringComparison.Ordinal) && !words.StartsWith("exile each ", StringComparison.Ordinal))
            return null;
        return GroupRemovalFamily.ReadRemoval(SliceInfo.Sentence(words) + ".");
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        GroupRemovalFamily.PrintRemoval(effect) is { } words ? SliceInfo.Lower(words[..^1]) : null;
}
