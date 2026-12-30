using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Target creature you control gains protection from the color of your choice until end of turn", with the two
/// longer choices, for one declared target in a spell, an activated ability or a trigger (CR 608.2d, 702.16a, 514.2). The
/// words of the target are the shared target reader's, so "another" is a rule of the target.</summary>
internal sealed class ChosenProtectionRow : TriggerInstructionRow
{
    private const string Gains = " gains protection from ";
    private const string Ending = " of your choice until end of turn";

    internal override string Id => "chosen-protection";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainChosenProtection),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [], Ending);

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainChosenProtection;

    internal override bool ReservesLegacyRecords => false;

    // This row has no legacy trigger route.
    internal override bool Matches(EffectDef effect) => false;

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.GainChosenProtection { Who: Affected.Target { Distributive: false, JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        One(targets, ZoneType.Battlefield) && targets[0] is { Min: 1, CountIsX: false, MaximumQuantity: null, EachOpponent: false };

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.GainChosenProtection { Who: Affected.Target target } ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var words = SliceInfo.Sentence(phrase.Text);
        var gains = words.IndexOf(Gains, StringComparison.Ordinal);
        var ending = words.Length - Ending.Length;
        if (gains <= 0 || ending < gains + Gains.Length || !words.EndsWith(Ending, StringComparison.Ordinal)
            || Choice(words[(gains + Gains.Length)..ending]) is not { } choice
            || EffectPhrases.Subject(session, phrase, words[..gains]) is not Affected.Target who) return null;
        return new EffectDef.GainChosenProtection(who, choice);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GainChosenProtection { Who: var who, Choice: var choice }
            ? renderer.Render(NodeKind.Filter, who) + Gains + Words(choice) + Ending
            : null;

    private static ProtectionChoice? Choice(string words)
    {
        foreach (var choice in Enum.GetValues<ProtectionChoice>())
            if (words == Words(choice)) return choice;
        return null;
    }

    private static string Words(ProtectionChoice choice) => choice switch
    {
        ProtectionChoice.Color => "the color",
        ProtectionChoice.ColorlessOrColor => "colorless or from the color",
        ProtectionChoice.ArtifactsOrColor => "artifacts or from the color",
        _ => throw new InvalidOperationException($"No words for the choice {choice}."),
    };
}
