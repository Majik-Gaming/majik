using Majik.Core.Primitives;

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

        internal override IEnumerable<LinkDef> Links => Steps.SelectMany(step => step.Links);

        internal override Cards.BotIntent Intent => Steps.Aggregate(Cards.BotIntent.None, (all, step) => all | step.Intent);

        internal override async ValueTask Resolve(EffectContext context)
        {
            // An animation and its own combat rider are synchronous changes to the same object.
            // Register both in one batch so observers see the completed animation and its restriction.
            if (Steps is [AnimateSelf animation, RestrictCombat { Who: Affected.ThisObject } restriction])
            {
                if (context.CurrentSource is { Zone: Zones.ZoneType.Battlefield, ActiveEffects: { } effects } source)
                {
                    using var batch = Fx.ChangeTogether(effects);
                    animation.Register(source, effects);
                    restriction.Register(source, effects);
                }
                return;
            }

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

    /// <summary>A continuous change to the objects its subject names (CR 611.2c).</summary>
    private interface IChangesAGroup
    {
        Affected Who { get; }

        ValueTask Change(EffectContext context, IReadOnlyList<object> group);
    }
}
