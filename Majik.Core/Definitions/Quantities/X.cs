namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"X": the value announced for the ability (CR 107.3, 602.2b).</summary>
    public sealed record X : QuantityDef
    {
        internal override int? XMultiplier => 1;
        internal override string SacrificeCountWords => "X";
        internal override int Evaluate(EffectContext context) => context.X;
        internal override int OnEntry(Effects.ZoneMoveIntent entry, Cards.Permanent source, Players.Player you) =>
            entry.CastX ?? 0; // CR 107.3m, 707.10
        internal override bool NeedsCastValues => true;
        internal override string? ResolutionManaWords(int basis, int targetSlot) => basis == 0 ? "{X}" : null;
        internal override int? ForecastResolutionAmount(Players.Player caster, Cards.ICard casting, Spells.ISpell target, int? announcedX) =>
            announcedX;
        internal override bool AboveZero(Game.SpellEmptinessProbe probe) => probe.X is not 0;
        internal override string? SourceIn(CardText.DefinitionSourceWriter writer) => "QuantityDef.AnnouncedX";
    }
}
