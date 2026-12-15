using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The Bottomless Pool // Locker Room factory uses these frames outside the generated definitions (#6187).</summary>
internal static class RoomDoorFramesCases
{
    internal sealed class UnlockBounceDefCase : NoGeneratedCardYetFrameCase<UnlockBounceDef>
    {
        protected override UnlockBounceDef Make() => new UnlockBounceDef(0);
    }

    internal sealed class CombatHitDrawDefCase : NoGeneratedCardYetFrameCase<CombatHitDrawDef>
    {
        protected override CombatHitDrawDef Make() => new CombatHitDrawDef(1);
    }
}
