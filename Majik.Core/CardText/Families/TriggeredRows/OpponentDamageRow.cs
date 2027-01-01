using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The source deals a fixed amount of damage to each opponent (CR 120.1).</summary>
internal sealed class OpponentDamageRow : TriggerInstructionRow
{
    internal override string Id => "opponent-damage";
    internal override InstructionHost JoinedHosts =>
        InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = [" deals "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);
    // A spell's step after another sentence (CR 608.2c): the spell names itself, whose capital the split lowered.
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        host == InstructionHost.Spell
            ? FixedOpponentDamage.Read(phrase with { Text = SliceInfo.Sentence(phrase.Text) }) : null;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.DealDamage),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, [], FixedOpponentDamage.Opponents);
    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.DealDamage { PrintedSource: "he" or "she" }
            ? TriggerOffer.Source | TriggerOffer.It
            : Named((effect as EffectDef.DealDamage)?.PrintedSource, TriggerOffer.Source);
    internal override bool Records(EffectDef effect) => effect is EffectDef.DealDamage;
    internal override bool Matches(EffectDef effect) => FixedOpponentDamage.HasShape(effect);
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => FixedOpponentDamage.Read(phrase);
    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        FixedOpponentDamage.Read(phrase.Text.StartsWith("This ", StringComparison.Ordinal)
                || phrase.Text.StartsWith("It ", StringComparison.Ordinal)
            ? phrase with { Text = SliceInfo.Lower(phrase.Text) } : phrase);

    internal override string? Render(EffectDef effect, IRenderer renderer) => FixedOpponentDamage.Render(effect);
}
