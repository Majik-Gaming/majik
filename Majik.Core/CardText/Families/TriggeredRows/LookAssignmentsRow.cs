using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class LookAssignmentsRow : TriggerInstructionRow
{
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => "look-assignments";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.LookAssignments), Hosts,
        ["look at the top ", "look at twice X ", "look at that many ", "domain — look at the top ", "reveal the top ",
            "reveal that many ", "strange new worlds — reveal the top ", "choose "]);
    internal override bool UsesOnlyController => true;
    internal override bool UsesControllerAlone(EffectDef effect) => effect.EventAmountNeeds == TriggerOffer.None;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAssignments;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAssignments look && LookAssignmentsPhrase.Print(look) is not null;
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.EventAmountNeeds | (effect is EffectDef.LookAssignments { Entry: EffectDef.BattlefieldEntry.Attacking }
            ? TriggerOffer.Attack : TriggerOffer.None)
        | (effect is EffectDef.LookAssignments { Destination: EffectDef.LookDestination.Battlefield, ReadsAnnouncedX: true }
            ? TriggerOffer.AnnouncedX : TriggerOffer.None);
    internal override TriggerOffer Needs(EffectDef effect, InstructionHost host) =>
        host == InstructionHost.Trigger ? Needs(effect) : effect.EventAmountNeeds;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.LookAssignments { Destination: EffectDef.LookDestination.Battlefield }
        || trigger is TriggerDef.EntersSelf or TriggerDef.DiesSelf
        || TriggerProduct.EventOf(trigger)?.Offers(trigger).HasFlag(TriggerOffer.Once) == true;
    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        (effect is not EffectDef.LookAssignments { Entry: EffectDef.BattlefieldEntry.Attacking } || host == InstructionHost.Trigger)
        && (host == InstructionHost.Spell || effect is EffectDef.LookAssignments { Count: not QuantityDef.CastManaSpent }
            && (host == InstructionHost.Activation || !effect.ReadsAnnouncedX
                || effect is EffectDef.LookAssignments { Destination: EffectDef.LookDestination.Battlefield }));

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => LookAssignmentsPhrase.Read(phrase);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        InstructionRows.MayRead(phrase.Text, host) ? LookAssignmentsPhrase.Read(phrase) : null;
    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAssignments look && LookAssignmentsPhrase.Print(look) is { } words
            ? SliceInfo.Lower(words) : null;
}
