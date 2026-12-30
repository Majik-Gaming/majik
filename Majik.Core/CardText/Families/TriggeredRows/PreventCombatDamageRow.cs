using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Combat-damage prevention lasts through all combats of the turn (CR 510.2, 514.2, 615.1, 615.5).</summary>
internal sealed class PreventCombatDamageRow : TriggerInstructionRow
{
    internal const string Partition = "prevent-combat-damage";
    private const string Words = "prevent all combat damage that would be dealt this turn";

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PreventCombatDamageThisTurn),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation, [Words]);
    internal override bool ReservesLegacyRecords => false;
    internal override bool UsesOnlyController => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.PreventCombatDamageThisTurn;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PreventCombatDamageThisTurn { ExceptSubtype: null };
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Words, StringComparison.OrdinalIgnoreCase) ? new EffectDef.PreventCombatDamageThisTurn(null) : null;
    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Words : null;
}
