using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Objects] don't untap during their controller's next untap step", and the same after "tap [them]" as one
    /// instruction (CR 701.26a, 502.3, 611.2b). The objects are fixed at resolution. Each is held in the next untap step
    /// of the player who controls it at that step, even if it was already tapped when named. The restriction applies to
    /// that incarnation (CR 400.7). <see cref="Yours"/> is
    /// "your next untap step": the ability's controller's only (CR 109.5). A group qualified by a target player names
    /// that player's untap step, with the membership fixed as this instruction resolves (CR 502.3, 608.2c).
    /// <para>The other fields are printed words. <see cref="Subject"/> is what the sentence that holds calls them ("it",
    /// "that creature", "those creatures", "this land"), or null where it names its targets itself.</para></summary>
    public sealed record DoesNotUntapNextStep(Affected Who) : EffectDef
    {
        /// <summary>The instruction taps them first.</summary>
        public bool TapFirst { get; init; }

        public bool Yours { get; init; }

        public string? Subject { get; init; }

        /// <summary>"Tap it and it doesn't untap", in one sentence.</summary>
        public bool JoinedByAnd { get; init; }

        /// <summary>"Their controllers' next untap steps".</summary>
        public bool PluralSteps { get; init; }

        // Holding its own source is the price of an ability; holding anything else is aimed at an opponent.
        internal override BotIntent Intent => Who is Affected.ThisObject ? BotIntent.None : BotIntent.Removal;

        internal override int WatchedDamageTargetValue(object target, in WatchedDamageTargetWorth worth) =>
            target is Permanent permanent ? worth.ForHarming(permanent, 2) : 0;

        // One already tapped is held all the same. Without the tap, an untapped one has nothing to be held from.
        public override RecipientChange? DescribeRecipientChange() => Who is Affected.ThisObject ? null
            : new(Who, Helps: false, Temporary: true, LeavesTapped: TapFirst ? null : false, Holds: true);

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var fields = new List<string>(5);
            if (TapFirst) fields.Add("TapFirst = true");
            if (Yours) fields.Add("Yours = true");
            if (Subject is not null) fields.Add($"Subject = {DefinitionLiterals.Literal(Subject)}");
            if (JoinedByAnd) fields.Add("JoinedByAnd = true");
            if (PluralSteps) fields.Add("PluralSteps = true");
            var set = fields.Count == 0 ? "" : $" {{ {string.Join(", ", fields)} }}";
            return $"new EffectDef.DoesNotUntapNextStep({who}){set}";
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            // The selected group stays fixed. Its named player's step stays fixed too, even if a member changes control.
            var seat = Who is Affected.ControlledByTarget byTarget ? context.Target(byTarget.Slot) as Player
                : Yours ? context.Controller : null;

            // Record the selected incarnations before announcing any taps (CR 400.7), then tap them as one event.
            foreach (var permanent in group.OfType<Permanent>())
            {
                if (!permanent.IsPresentOnBattlefield) continue;
                if (seat is not null) UntapStepRestrictions.SkipNextUntapStepOf(permanent, seat);
                else UntapStepRestrictions.SkipItsControllersNextUntapStep(permanent);
            }
            if (TapFirst) Fx.TapTogether(group, context.Controller);

            return ValueTask.CompletedTask;
        }
    }
}
