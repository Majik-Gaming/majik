using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Spells;

/// <summary>CR 608.2n and 616.1: replacements specific to the resolution of this spell.</summary>
internal sealed record SpellResolutionMove : ZoneMoveIntent
{
    internal SpellResolutionMove(ZoneMoveIntent move, Spell spell) : base(move)
    {
        Caster = spell.Controller;
        Buyback = spell.ReturnToHandOnResolution;
        Rebound = SpellStackExit.CanRebound(spell);
        ExileOnExit = spell.ExileWhenLeavesStack;
    }

    internal Player Caster { get; }
    internal bool Buyback { get; }
    internal bool Rebound { get; }
    internal bool ExileOnExit { get; }
    internal bool Rebounded { get; init; }

    internal static readonly IReplacementEffect<ZoneMoveIntent> ExileForRebound = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is SpellResolutionMove { ToZone: ZoneType.Graveyard },
        static (move, _) => (SpellResolutionMove)move with { ToZone = ZoneType.Exile, Rebounded = true }, tag: "Rebound");

    internal static readonly IReplacementEffect<ZoneMoveIntent> ReturnForBuyback = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is SpellResolutionMove { ToZone: ZoneType.Graveyard },
        static (move, _) => move with { ToZone = ZoneType.Hand }, tag: "Buyback");

    // CR 702.34a and 702.180a: still applies if buyback changes the destination to hand.
    internal static readonly IReplacementEffect<ZoneMoveIntent> ExileForAlternativePrice = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is SpellResolutionMove { ToZone: not ZoneType.Exile },
        static (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Exile when the spell leaves the stack");
}
