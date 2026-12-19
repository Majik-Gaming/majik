using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefShufflePermanentAndRevealCase : RecordCase<EffectDef.ShufflePermanentAndReveal>
{
    protected override EffectDef.ShufflePermanentAndReveal Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() => [new EffectDef.ShufflePermanentAndReveal(new Affected.Target(1))];
}
