using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefLoseKeywordCase : RecordCase<EffectDef.LoseKeyword>
{
    protected override EffectDef.LoseKeyword Make() => new("Flying");
}
