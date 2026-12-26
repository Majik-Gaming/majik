using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.ReturnExiledToBattlefield"/> (CR 607.2a).</summary>
internal sealed class EffectDefReturnExiledToBattlefieldCase : RecordCase<EffectDef.ReturnExiledToBattlefield>
{
    protected override EffectDef.ReturnExiledToBattlefield Make() => new();
}
