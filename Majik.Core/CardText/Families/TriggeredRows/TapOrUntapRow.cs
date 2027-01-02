using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The same resolution choice on a spell, activated ability or triggered ability.</summary>
internal sealed class TapOrUntapRow : TriggerInstructionRow
{
    internal override string Id => "tap-or-untap";
    internal override bool SaysItsOwnMay => true;
    internal override bool UsesOnlyController => true;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.TapOrUntap),
        InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger, [TapOrUntapEffectFamily.Verb]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.TapOrUntap;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.TapOrUntap { Who: Affected.Target { Distributive: false, JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [{ Min: 1, Max: 1 } slot] && TapWords.Proved(slot);

    internal override int? TargetSlot(EffectDef effect) => effect.JoinedTargetSlot;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith(TapOrUntapEffectFamily.Verb, StringComparison.OrdinalIgnoreCase)
            ? session.Read<EffectDef.TapOrUntap>(NodeKind.Effect, phrase) : null;

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords => [TapOrUntapEffectFamily.Verb];
    internal override bool Joins(EffectDef effect) => Matches(effect);

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        phrase.Text.StartsWith(TapOrUntapEffectFamily.Verb, StringComparison.OrdinalIgnoreCase)
            ? grammar.Read<EffectDef.TapOrUntap>(NodeKind.Effect, phrase) : null;
}
