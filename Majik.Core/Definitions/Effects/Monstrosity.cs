using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Monstrosity with a fixed number (CR 701.37a–b). The resolving ability names the object it was
    /// activated from (CR 400.7), and the designation is gained even if replacements prevent the counters (CR 609.3).</summary>
    public sealed record Monstrosity : EffectDef
    {
        public Monstrosity(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            Count = count;
        }

        public int Count { get; }

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (resolution.Source is not { IsMonstrous: false } source || !resolution.SourceIsStillThatPermanent(source))
                return ValueTask.CompletedTask;

            if (Count > 0) CountersService.Add(source, CounterType.PlusOnePlusOne, Count, putBy: resolution.Controller);
            if (resolution.SourceIsStillThatPermanent(source)) source.BecomeMonstrous();
            return ValueTask.CompletedTask;
        }
    }
}
