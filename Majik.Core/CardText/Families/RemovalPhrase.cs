using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// What follows "destroy" or "exile": the words of a group, or the chosen battlefield targets (CR 115.1, 701.8, 701.13).
/// The target phrase is read by
/// <see cref="TargetPhraseFamily"/> and becomes a target of the ability being read. One slot is one
/// <see cref="Affected.Target"/> whatever its count, and names every pick of the slot when it takes more than one.
/// </summary>
internal static class RemovalPhrase
{
    /// <summary>Whether the words name a group, which is no target (CR 115.1a).</summary>
    internal static bool NamesAGroup(ReadOnlySpan<char> words) =>
        words.StartsWith("all ", StringComparison.Ordinal) || words.StartsWith("each ", StringComparison.Ordinal);

    internal static string WriteGroup(Affected.Each group) => AffectedGroupFamily.PrintInstructionGroup(group, activated: true)
        ?? throw new InvalidOperationException($"\"Destroy\" and \"exile\" have no words for {group}.");

    internal static TargetSpec? ReadTarget(Phrase phrase, string targets, IGrammar grammar, bool exactX = false) =>
        grammar.Read<TargetSpec>(NodeKind.Filter, phrase with
        {
            Text = targets,
            ExactX = exactX,
        }) is { } spec && NamesBattlefieldTarget(spec)
            ? spec : null;

    internal static bool NamesBattlefieldTarget(TargetSpec spec) =>
        spec.Filter is ZoneSelector { Zone: ZoneType.Battlefield }
            or AnnouncedXSelector { Basis: ZoneSelector { Zone: ZoneType.Battlefield } };

    internal static Affected.Target? Read(Phrase phrase, string targets, IGrammar grammar, bool exactX = false) =>
        ReadTarget(phrase, targets, grammar, exactX) is { } spec ? Declare(grammar, spec) : null;

    internal static Affected.Target Declare(IGrammar grammar, TargetSpec spec) =>
        new(grammar.DeclareTarget(spec), Distributive: spec.Max > 1);

    /// <summary>The slot of <paramref name="who"/> as printed, and whether it takes more than one target.</summary>
    internal static (string Text, bool Several) Write(Affected who, IRenderer renderer)
    {
        if (who is Affected.Target { JoinedSource: null } target && renderer.Target(target.Slot) is var spec
            && target.Distributive == spec.Max > 1)
            return (spec == TargetSpec.CreatureDefendingPlayerControls
                || spec.Filter is DescribedSelector && spec == TargetSpec.NonlandPermanent()
                ? spec.Description : renderer.Render(NodeKind.Filter, spec), spec.Max > 1);
        throw new InvalidOperationException($"\"Destroy\" and \"exile\" name chosen targets, not {who}.");
    }
}
