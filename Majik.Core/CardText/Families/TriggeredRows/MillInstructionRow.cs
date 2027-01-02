using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed mills in triggers and activations (CR 701.17). A defender or event player comes
/// from the event. An optional mill with a target announces it before the controller decides (CR 603.3d, 603.5).</summary>
internal sealed class MillInstructionRow : TriggerInstructionRow
{
    internal const string Partition = "players-mill";
    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Mill),
        InstructionHost.Trigger | InstructionHost.Activation, MillEffectFamily.Players.Prefixes);

    internal override bool Records(EffectDef effect) => effect is EffectDef.Mill;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Mill { Count: QuantityDef.Fixed { Value: >= 1 and <= 20 } }
        || effect is EffectDef.Mill { Who: Drawers.TriggeringPlayer, Count: var count }
            && QuantityDef.TriggeringEventAmount.IsDamage(count);
    internal override bool Joins(EffectDef effect) => effect is EffectDef.Mill
        { Who: Drawers.You or Drawers.Each or Drawers.Target, Count: QuantityDef.Fixed };
    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = [.. MillEffectFamily.Players.Prefixes, "you mill "];
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith("target ", StringComparison.Ordinal) || phrase.Text.StartsWith("each ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("you mill ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("mill ", StringComparison.Ordinal)
                ? MillEffectFamily.ReadNamed(phrase.Text, grammar) : null;
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.Mill
        { Who: Drawers.You or Drawers.Target or Drawers.TriggeringPlayer, ExplicitYou: false };
    // A token's quoted ability has its own creation and binding proof (CR 111.3, 201.5).
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is not TriggerDef.AttacksSelf { PrintedReference: "this token" };
    internal override string OptionalWords(string words) => MillEffectFamily.Players.Optional(words);
    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.Mill)?.Who is Drawers.Target target
        ? target.Slot : null;
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => TargetSlot(effect) is not null
        ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);
    internal override TriggerOffer Needs(EffectDef effect) => NamedPlayerWords.Needs((effect as EffectDef.Mill)?.Who) | effect.EventAmountNeeds;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Contains("mill ", StringComparison.Ordinal) || phrase.Text.Contains("mills ", StringComparison.Ordinal)
            ? MillEffectFamily.ReadNamed(phrase.Text, session, phrase.EventAmount) : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        MillEffectFamily.ReadNamed(SliceInfo.Lower(phrase.Text), session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Mill mill && Matches(mill) ? MillEffectFamily.RenderWords(mill, renderer) : null;
}
