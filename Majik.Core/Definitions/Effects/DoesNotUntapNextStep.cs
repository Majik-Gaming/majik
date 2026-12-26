using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Objects] don't untap during their controller's next untap step", and the same after "tap [them]" as one
    /// instruction (CR 701.26a, 502.3, 611.2b). Each object the words name as it resolves is held in the untap step of
    /// whoever controls it then; one already tapped is held too, and a new object is not (CR 400.7). <see cref="Yours"/> is
    /// "your next untap step": the ability's controller's only (CR 109.5).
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
            if (TapFirst)
            {
                using var change = Affecting.ChangeTogether(group);
                foreach (var permanent in group.OfType<Permanent>())
                    Fx.Tap(permanent, context.Controller);
            }

            foreach (var permanent in group.OfType<Permanent>())
            {
                if (permanent.Zone != Zones.ZoneType.Battlefield) continue;
                if (Yours) UntapStepRestrictions.SkipNextUntapStepOf(permanent, context.Controller);
                else UntapStepRestrictions.SkipItsControllersNextUntapStep(permanent);
            }

            return ValueTask.CompletedTask;
        }
    }
}
