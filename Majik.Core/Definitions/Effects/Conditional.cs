using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>A later "If ..." or "Then if ..." of the ordered steps: follow the instruction if its condition holds when it is
    /// reached (CR 608.2c, 608.2h). The steps before it, with the choices of their replacements, are finished by then, and nobody
    /// has had priority. It never decides whether the ability triggers or resolves: that is the frame's own "if" (CR 603.4).</summary>
    internal sealed record Conditional(ConditionDef Condition, EffectDef Then) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override BotIntent Intent => Then.Intent;
        internal override bool ExilesGraveyardTarget(int slot) => Then.ExilesGraveyardTarget(slot);
        internal override string? SelfWords => Then.SelfWords;
        internal override bool ReadsAnnouncedX => Then.ReadsAnnouncedX;
        internal override bool ReadsCastSpellPower => Then.ReadsCastSpellPower;
        internal override bool NamesTriggeringCast => Then.NamesTriggeringCast;
        internal override Payments.PaymentPreference? PaymentWish =>
            (Condition as ConditionDef.CountAtLeast)?.PaymentWish() ?? Then.PaymentWish;
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;
        internal override bool ContainsModalChoice => Then.ContainsModalChoice;
        internal override IEnumerable<LinkDef> Links => Then.Links;
        public override bool DrawsAnnouncedX() => Then.DrawsAnnouncedX();
        internal override bool IncludesDamage(Func<DealDamage, bool> includes) => Then.IncludesDamage(includes);

        public override bool TakesLife() => Then.TakesLife();

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(0, Then.CardsTakenFromLibrary(probe, player));

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(0, Then.LifeChange(probe, player));

        // A condition about the target leaves the instruction's worth what it is, for the targets that pass it
        // (ConditionalTargetPolicy keeps the others from the bots).
        public override RecipientChange? DescribeRecipientChange() =>
            Condition is ConditionDef.TargetIs ? Then.DescribeRecipientChange() : null;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            Condition is ConditionDef.TargetIs ? Then.ModeWorth(view) : base.ModeWorth(view);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Condition(Condition) is { } test && Then.SourceIn(writer) is { } step
                ? $"new EffectDef.Conditional({test}, {step})" : null;

        internal override ValueTask Resolve(EffectContext context) =>
            Condition.Holds(context) ? Then.Resolve(context) : ValueTask.CompletedTask;
    }
}
