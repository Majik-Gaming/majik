using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One instruction for all damage or combat damage this turn (CR 514.2, 615.1, 615.6).</summary>
internal sealed class PreventCombatDamageRow : TriggerInstructionRow
{
    internal const string Partition = "prevent-combat-damage";
    private const InstructionHost Hosts = InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PreventAllDamageThisTurn), Hosts, [DamageMatchPhrase.Prefix])
    { RequiredText = " this turn" };

    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => effect is EffectDef.PreventAllDamageThisTurn;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override InstructionHost JoinedHosts => Hosts;
    internal override IReadOnlyList<string> JoinedWords { get; } = [DamageMatchPhrase.Prefix];

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadEffect(phrase, session);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => ReadEffect(phrase, grammar);

    private static EffectDef? ReadEffect(Phrase phrase, IGrammar grammar) =>
        DamageMatchPhrase.Read(phrase, grammar) is { } read ? new EffectDef.PreventAllDamageThisTurn(read.Match, read.Wording) : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PreventAllDamageThisTurn shield && shield.DeclaredTargets() == targets.Count;

    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;

    internal override TriggerOffer Needs(EffectDef effect) => effect.SelfWords is { } words
        ? Named(words, TriggerOffer.SourcePermanent) : TriggerOffer.None;

    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.PreventAllDamageThisTurn shield && shield.SelfWords is null && shield.DeclaredTargets() == 0;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PreventAllDamageThisTurn shield ? DamageMatchPhrase.Print(shield.Damage, shield.Wording, renderer) : null;
}
