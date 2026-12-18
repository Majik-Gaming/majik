using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.ReturnExiledToHand"/> (#5662).</summary>
internal sealed class EffectDefReturnExiledToHandCase : RecordCase<EffectDef.ReturnExiledToHand>
{
    protected override EffectDef.ReturnExiledToHand Make() => new EffectDef.ReturnExiledToHand();
}
