using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.CardText;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>A resolution instruction conditioned on the triggering spell's power at this step (CR 608.2c, 608.2h).</summary>
    internal sealed record IfCastSpellPower(ObjectFilter.PowerCompared Bound, EffectDef Then) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        internal override bool ReadsCastSpellPower => true;

        internal override IEnumerable<LinkDef> Links => Then.Links;

        internal override Cards.BotIntent Intent => Then.Intent;

        internal override string? SelfWords => Then.SelfWords;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } effect
                ? writer.Using("Majik.Core.Targeting", $"new EffectDef.IfCastSpellPower(new ObjectFilter.PowerCompared("
                    + $"{DefinitionLiterals.Number(Bound.Value)}, {(Bound.AtLeast ? "true" : "false")}), {effect})")
                : null;

        public override bool TakesLife() => Then.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, Then.LifeChange(probe, player));

        internal override ValueTask Resolve(EffectContext context) =>
            context.Resolution.TriggeringCastSpellPower is { } power && Bound.Includes(power)
                ? Then.Resolve(context)
                : ValueTask.CompletedTask;
    }
}
