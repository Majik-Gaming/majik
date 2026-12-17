using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>The permanent's own "enters tapped unless …" replacement (CR 614.1d, 614.12).
/// The condition supplies the printed predicate, shared by the definition and the live replacement.</summary>
public sealed record EntersTappedUnlessDef(EntersUntappedCondition Condition) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(new ConditionalEntersTappedReplacement(context.Card, Condition));
}
