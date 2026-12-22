using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Gets +1/+1 and gains flying": the instructions in the order printed, each
    /// done in full before the next (CR 608.2c).</summary>
    public sealed record Sequence : EffectDef
    {
        public Sequence(Seq<EffectDef> steps)
        {
            if (steps.Count < 2) throw new ArgumentException("A sequence has at least two steps.", nameof(steps));
            Steps = steps;
        }

        public Seq<EffectDef> Steps { get; }

        /// <summary>The printed words between the steps, one fewer than the steps, or none for a shape whose family
        /// prints it (pump and grant). Printed words only: resolution never reads them.</summary>
        public Seq<StepJoin> Joins
        {
            get => _joins;
            init => _joins = value.Count == 0 || value.Count == Steps.Count - 1
                ? value
                : throw new ArgumentException("One join between each two steps.", nameof(value));
        }

        /// <summary>How each step prints its subject, one per step, or none when each prints as its own family prints
        /// it. Printed words only.</summary>
        public Seq<StepSubject> Subjects
        {
            get => _subjects;
            init => _subjects = value.Count == 0 || value.Count == Steps.Count && value.Any(s => s != StepSubject.Usual)
                ? value
                : throw new ArgumentException("A subject for each step, not all usual.", nameof(value));
        }

        private readonly Seq<StepJoin> _joins;
        private readonly Seq<StepSubject> _subjects;

        // What the steps say of themselves, for a joined line. The other sequences keep what they said before.
        internal override bool ReadsAnnouncedX => Joins.Count > 0 ? Steps.Any(step => step.ReadsAnnouncedX) : base.ReadsAnnouncedX;

        internal override Affected.Each? Removes =>
            Joins.Count > 0 ? Steps.Select(step => step.Removes).FirstOrDefault(found => found is not null) : null;

        // A spell of several instructions changes nothing only when each of them says it would change nothing.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell
        {
            get
            {
                if (Joins.Count == 0) return null;
                var checks = Steps.Select(step => step.WouldChangeSpell).ToArray();
                return checks.Contains(null) ? null : probe => checks.Any(check => check!(probe));
            }
        }

        internal override string? SelfWords => Steps.Select(step => step.SelfWords).FirstOrDefault(words => words is not null);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var steps = Steps.Select(step => step.SourceIn(writer)).ToArray();
            if (steps.Contains(null)) return null;
            var words = new List<string>(2);
            if (Joins.Count > 0) words.Add($"Joins = Seq.Of({string.Join(", ", Joins.Select(join => $"EffectDef.StepJoin.{join}"))})");
            if (Subjects.Count > 0)
                words.Add($"Subjects = Seq.Of({string.Join(", ", Subjects.Select(subject => $"EffectDef.StepSubject.{subject}"))})");
            var printed = words.Count == 0 ? "" : $" {{ {string.Join(", ", words)} }}";
            return $"new EffectDef.Sequence(Seq.Of<EffectDef>({string.Join(",\n                ", steps)})){printed}";
        }

        internal override bool ReadsCastSpellPower => Steps.Any(step => step.ReadsCastSpellPower);

        internal override bool ContainsModalChoice => Steps.Any(step => step.ContainsModalChoice);

        internal override IEnumerable<LinkDef> Links => Steps.SelectMany(step => step.Links);

        internal override Cards.BotIntent Intent => Steps.Aggregate(Cards.BotIntent.None, (all, step) => all | step.Intent);

        internal override async ValueTask Resolve(EffectContext context)
        {
            Affected? who = null;
            IReadOnlyList<object> group = [];
            foreach (var step in Steps)
            {
                // "Creatures you control with power 2 or less get +1/+1 and gain trample": what one subject names is fixed once for
                // every change made to it (CR 611.2c), so the 3/3 the first change made of a 2/2 gains trample too.
                if (step is IChangesAGroup change)
                {
                    if (!change.Who.Equals(who)) (who, group) = (change.Who, change.Who.Resolve(context));
                    await change.Change(context, group).ConfigureAwait(false);
                }
                else
                {
                    who = null;
                    await step.Resolve(context).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>The printed words between two instructions of one line (CR 608.2c): "and", ", then", a new sentence,
    /// a sentence that opens with "Then", and the commas of a list of three or more.</summary>
    public enum StepJoin
    {
        And,
        CommaThen,
        Sentence,
        SentenceThen,
        Comma,
        CommaAnd,
    }

    /// <summary>How a step of a line prints its subject: as its family prints it, with "you" where the family
    /// prints none ("you draw two cards"), or with none, carried from the step before ("and lose 2 life").</summary>
    public enum StepSubject
    {
        Usual,
        Named,
        Shared,
    }

    /// <summary>A continuous change to the objects its subject names (CR 611.2c).</summary>
    private interface IChangesAGroup
    {
        Affected Who { get; }

        ValueTask Change(EffectContext context, IReadOnlyList<object> group);
    }
}
