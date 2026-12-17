using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>The permanent's own tapped-entry replacement that a player's life total lifts: "enters tapped unless a
/// player has <paramref name="Life"/> or less life" (CR 614.1d, 614.12).</summary>
public sealed record EntersTappedUnlessPlayerLifeDef(int Life) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(new ConditionalEntersTappedReplacement(context.Card, new APlayerHasLifeAtMost(Life)));
}
