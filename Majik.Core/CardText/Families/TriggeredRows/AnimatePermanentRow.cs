using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Target land you control becomes a 3/3 Elemental creature with haste until end of turn. It's still a land", for
/// one declared target in a spell, an activated ability or a trigger. The words of the new creature are
/// <see cref="AnimateArtifactEffectFamily"/>'s, so a permanent animating itself and another one are read alike
/// (CR 205.1b, 613.1d–f, 613.4b, 514.2).</summary>
internal sealed class AnimatePermanentRow : TriggerInstructionRow
{
    private const string Becomes = " becomes ";
    private const string Ending = " until end of turn" + AnimateArtifactEffectFamily.LandRetention;

    internal override string Id => "animate-permanent";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.AnimatePermanent),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [], Ending);

    internal override bool Records(EffectDef effect) => effect is EffectDef.AnimatePermanent;

    internal override bool ReservesLegacyRecords => false;

    // This row has no legacy trigger route.
    internal override bool Matches(EffectDef effect) => false;

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.AnimatePermanent { SizeFromManaValue: false, UntilYourNextTurn: false, Who: Affected.Target { Distributive: false, JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        One(targets, ZoneType.Battlefield) && targets[0] is { Min: 1, CountIsX: false, MaximumQuantity: null, EachOpponent: false }
        // "It's still a land" is said of a land.
        && targets[0].Description.Contains("land", StringComparison.Ordinal);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.AnimatePermanent { Who: Affected.Target target } ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var words = SliceInfo.Sentence(phrase.Text);
        var becomes = words.IndexOf(Becomes, StringComparison.Ordinal);
        var ending = words.Length - Ending.Length;
        if (becomes <= 0 || ending < becomes + Becomes.Length || !words.EndsWith(Ending, StringComparison.Ordinal)
            || AnimateArtifactEffectFamily.ReadBody(words[(becomes + Becomes.Length)..ending], phrase, session)
                is not { Artifact: false, AllCreatureTypes: false } body
            || EffectPhrases.Subject(session, phrase, words[..becomes]) is not Affected.Target who) return null;
        return new EffectDef.AnimatePermanent(who, body.Power, body.Toughness, body.Subtypes, body.Colors, body.Keywords);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.AnimatePermanent animation
            ? renderer.Render(NodeKind.Filter, animation.Who) + Becomes + AnimateArtifactEffectFamily.PrintBody(animation.Power,
                animation.Toughness, animation.Colors, animation.Subtypes, animation.Keywords, artifact: false,
                allCreatureTypes: false) + Ending
            : null;
}
