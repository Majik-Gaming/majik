using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class LookAssignmentsRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => "look-assignments";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.LookAssignments), Hosts,
        ["look at the top ", "look at twice X ", "look at that many ", "domain — look at the top ", "reveal the top ", "choose "],
        RequiredText: " into your hand");
    internal override bool UsesOnlyController => true;
    internal override bool UsesControllerAlone(EffectDef effect) => effect.EventAmountNeeds == TriggerOffer.None;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAssignments;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAssignments look && LookAssignmentsPhrase.Print(look) is not null;
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override TriggerOffer Needs(EffectDef effect) => effect.EventAmountNeeds;
    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        host == InstructionHost.Spell || effect is EffectDef.LookAssignments { Count: not QuantityDef.CastManaSpent }
            && (host == InstructionHost.Activation || !effect.ReadsAnnouncedX);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => LookAssignmentsPhrase.Read(phrase);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        InstructionRows.MayRead(phrase.Text, host) ? LookAssignmentsPhrase.Read(phrase) : null;
    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAssignments look && LookAssignmentsPhrase.Print(look) is { } words
            ? SliceInfo.Lower(words) : null;
}
