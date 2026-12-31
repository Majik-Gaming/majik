using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 603.7a–e, 514.2. Register a triggered ability for the rest of this turn.</summary>
    public sealed record RepeatThisTurn(TriggeredAbilityDef Trigger, bool UntilEndOfTurn = false) : EffectDef
    {
        public TriggeredAbilityDef Trigger { get; } = Trigger is
            { EachModeOncePerTurn: false, NamesGranter: false, RequiredAnchor: null, DamageDivision: null }
            && Trigger.When is not TriggerDef.Reflexive && !Trigger.Effect.ContainsModalChoice
            ? Trigger : throw new ArgumentException("A delayed frame must be independent of its registration.", nameof(Trigger));

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Trigger.Effect.CausesWatchedAction(trigger);

        internal override IEnumerable<LinkDef> Links => Trigger.Reads;

        internal override Cards.BotIntent Intent => Trigger.Effect.Intent;

        // The inner frame reads its own event, never the event that created the registration.
        internal override TriggerOffer EventAmountNeeds => TriggerOffer.None;

        internal override bool ReadsAnnouncedX => Trigger.Effect.ReadsAnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            TriggeredLineFamily.SourceOf(Trigger, writer) is { } frame
                ? $"new EffectDef.RepeatThisTurn({frame}{(UntilEndOfTurn ? ", UntilEndOfTurn: true" : "")})"
                : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (context.SourceCard is { } source && ResolvingGame.Triggers(resolution, null) is { } triggers)
            {
                var operands = DelayedObjectOperands.Capture(resolution, source, About.NoObject)
                    with { ExpiresAtCleanup = true };
                var created = Game.LogicalClockScope.Current.NextTimestamp();
                triggers.RegisterDelayed(new TriggerProgram.TurnScopedProgram(Trigger, created, context.X)
                    .Build(operands, context.Controller, identity: null));
            }
            return ValueTask.CompletedTask;
        }
    }
}
