using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.10e. Put as many counters of each selected kind as the recipient already has.</summary>
    public sealed record DoubleCounters(Affected Who, CounterType? Counter = null) : EffectDef
    {
        /// <summary>How a later instruction names the permanent the earlier instruction targeted.</summary>
        public enum PreviousTarget
        {
            It,
            ThatCreature,
        }

        /// <summary>The printed reference to a target already named by an earlier instruction (CR 608.2c).</summary>
        public PreviousTarget? EarlierTarget { get; init; }

        internal override string? SelfWords => Who.SelfWords;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var text = Counter is { } kind
                ? writer.Using("Majik.Core.Counters", $"new EffectDef.DoubleCounters({who}, {CardText.Families.PutCountersEffectFamily.SourceOf(kind)})")
                : $"new EffectDef.DoubleCounters({who})";
            return EarlierTarget is { } reference
                ? text + $" {{ EarlierTarget = EffectDef.DoubleCounters.PreviousTarget.{reference} }}" : text;
        }

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.DoubleCounters(this);

        internal override ValueTask Resolve(EffectContext context)
        {
            CountersService.DoubleTogether(Who.Resolve(context), Counter, context.Controller,
                Who is Affected.AttachedHost { OnlyWhileACreature: true });
            return ValueTask.CompletedTask;
        }
    }
}
