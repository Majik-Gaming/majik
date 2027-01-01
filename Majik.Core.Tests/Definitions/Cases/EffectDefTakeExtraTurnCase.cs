using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefTakeExtraTurnCase : RecordCase<EffectDef.TakeExtraTurn>
{
    protected override EffectDef.TakeExtraTurn Make() => new();
}
