using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.10e. Put as many counters of each selected kind as the recipient already has.</summary>
    public sealed record DoubleCounters(Affected Who, CounterType? Counter = null) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            return Counter is { } kind
                ? writer.Using("Majik.Core.Counters", $"new EffectDef.DoubleCounters({who}, {CardText.Families.PutCountersEffectFamily.SourceOf(kind)})")
                : $"new EffectDef.DoubleCounters({who})";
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
