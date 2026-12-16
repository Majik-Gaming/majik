using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>The permanent's own unconditional tapped-entry replacement (CR 614.1c, 614.12).</summary>
public sealed record EntersTappedDef : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(new EntersTappedReplacement(context.Card));
}
