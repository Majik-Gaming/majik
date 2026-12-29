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

        internal override bool HasInstructionValue => true;
        internal override int InstructionValue(Game.GameContext game, Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
            Value(source, givesUp, Count);

        internal static int Value(Cards.ICard source, Func<Cards.Permanent, bool>? givesUp, int count) =>
            source is Cards.Permanent { IsPresentOnBattlefield: true, IsMonstrous: false } permanent
            && givesUp?.Invoke(permanent) != true ? 1 + 2 * count : 0;

        internal override ValueTask Resolve(EffectContext context) => Apply(context, Count);

        internal static ValueTask Apply(EffectContext context, int count)
        {
            var resolution = context.Resolution;
            if (resolution.Source is not { IsMonstrous: false } source || !resolution.SourceIsStillThatPermanent(source))
                return ValueTask.CompletedTask;

            if (count > 0) CountersService.Add(source, CounterType.PlusOnePlusOne, count, putBy: resolution.Controller);
            if (resolution.SourceIsStillThatPermanent(source)) source.BecomeMonstrous();
            return ValueTask.CompletedTask;
        }
    }
}
