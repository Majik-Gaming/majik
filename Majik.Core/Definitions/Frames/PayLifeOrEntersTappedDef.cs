using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>Rules 614.1c, 614.12a and 119.4. The entering land's controller may pay the stated life
/// during entry. It enters tapped if no life is paid.</summary>
public sealed record PayLifeOrEntersTappedDef(int Life) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(new PayLifeOrEntersTappedReplacement(context.Card, Life));
}
