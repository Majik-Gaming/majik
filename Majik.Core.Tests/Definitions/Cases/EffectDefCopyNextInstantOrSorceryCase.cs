using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCopyNextInstantOrSorceryCase : RecordCase<EffectDef.CopyNextInstantOrSorcery>
{
    protected override EffectDef.CopyNextInstantOrSorcery Make() => new();

    internal override IEnumerable<object> Different() =>
        [new EffectDef.CopyNextInstantOrSorcery(UsesIt: true), new EffectDef.CopyNextInstantOrSorcery(Joined: true)];
}
