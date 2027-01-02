using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Return the current or last-known host to its owner's hand (CR 303.4m, 400.3, 608.2h).</summary>
internal sealed class ReturnHostRow : TriggerInstructionRow
{
    internal const string Partition = "return-host";
    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ReturnToOwnersHand),
        InstructionHost.Activation, ["return enchanted ", "return equipped "]);
    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { Who: var who }
        && (who is Affected.AttachedHost || IncludesAura(who));
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ReturnToOwnersHand { OneOwner: false } && Records(effect);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Host;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep }
        && ReturnToOwnersHandEffectFamily.ReturnsHostAndAttachments(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("return enchanted ", StringComparison.Ordinal)
        && phrase.Text.EndsWith(" attached to that creature to their owners' hands", StringComparison.Ordinal)
        && session.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, phrase) is { Who: Affected.AttachedHost, WithAuras: not null } effect
            ? effect : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, phrase);

    internal const string Together = "return enchanted creature and this Aura to their owners' hands";
    internal static Affected.Each HostAndAura { get; } = new(Selector.Permanents(ObjectFilter.AttachedHost | !ObjectFilter.Other));
    internal static bool IncludesAura(Affected who) => HostAndAura.Equals(who);
}
