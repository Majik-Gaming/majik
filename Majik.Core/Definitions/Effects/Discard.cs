using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>As this resolves, its controller chooses cards from their hand to discard (CR 608.2c–d, 701.9a–b).</summary>
    public sealed record Discard : EffectDef
    {
        public Discard(int count)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            Count = count;
        }

        public int Count { get; }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.Discard({DefinitionLiterals.Number(Count)})";

        internal override async ValueTask Resolve(EffectContext context) =>
            await DiscardChoice.DiscardAsync(context.Resolution, context.Controller, Count).ConfigureAwait(false);
    }
}
