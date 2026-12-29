using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Target permanent becomes an artifact in addition to its other types until end of turn", for one declared target
/// in a spell, an activated ability or a trigger (CR 205.1b, 613.1d, 514.2).</summary>
internal sealed class GainTypeRow : TriggerInstructionRow
{
    private const string Becomes = " becomes ";
    private const string Ending = " in addition to its other types until end of turn";

    // The card types that add nothing a permanent must then have, as a creature has a size (CR 208.1).
    private static readonly (string Words, CardType Type)[] Types =
        [("an artifact", CardType.Artifact), ("an enchantment", CardType.Enchantment)];

    internal override string Id => "gain-type";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainTypeUntilEndOfTurn),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [], Ending);

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainTypeUntilEndOfTurn;

    internal override bool ReservesLegacyRecords => false;

    // This row has no legacy trigger route.
    internal override bool Matches(EffectDef effect) => false;

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.GainTypeUntilEndOfTurn { Who: Affected.Target { Distributive: false, JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        One(targets, ZoneType.Battlefield) && targets[0] is { Min: 1, CountIsX: false, MaximumQuantity: null, EachOpponent: false };

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.GainTypeUntilEndOfTurn { Who: Affected.Target target } ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var words = SliceInfo.Sentence(phrase.Text);
        var becomes = words.IndexOf(Becomes, StringComparison.Ordinal);
        var ending = words.Length - Ending.Length;
        if (becomes <= 0 || ending < becomes + Becomes.Length || !words.EndsWith(Ending, StringComparison.Ordinal)) return null;
        var printed = words.AsSpan(becomes + Becomes.Length, ending - becomes - Becomes.Length);
        foreach (var (name, type) in Types)
            if (printed.SequenceEqual(name))
                return EffectPhrases.Subject(session, phrase, words[..becomes]) is Affected.Target who
                    ? new EffectDef.GainTypeUntilEndOfTurn(who, type) : null;
        return null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.GainTypeUntilEndOfTurn gain) return null;
        foreach (var (name, type) in Types)
            if (type == gain.Type) return renderer.Render(NodeKind.Filter, gain.Who) + Becomes + name + Ending;
        return null;
    }
}
