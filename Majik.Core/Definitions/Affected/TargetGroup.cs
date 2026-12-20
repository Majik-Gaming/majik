using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The legal objects of several printed target occurrences, acting on each
    /// object once as a group (CR 115.3, 608.2b, 608.2f).</summary>
    internal sealed record TargetGroup : Affected
    {
        public TargetGroup(Seq<int> slots)
        {
            if (slots.Count < 2 || slots.Any(slot => slot < 0) || slots.Distinct().Count() != slots.Count)
                throw new ArgumentException("A target group needs at least two distinct target slot indices.", nameof(slots));
            Slots = slots;
        }

        public Seq<int> Slots { get; }

        internal override bool OnlyWhileACreature => false;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.TargetGroup(Seq.Of({string.Join(", ", Slots.Select(slot => DefinitionLiterals.Number(slot)))}))";

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var group = new List<object>();
            foreach (var slot in Slots)
                foreach (var pick in context.Targets(slot))
                    if (seen.Add(pick)) group.Add(pick);
            return group;
        }
    }
}
