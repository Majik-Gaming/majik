using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>
/// "At the beginning of your next end step, ... for each of those cards that are still exiled": one delayed ability that
/// names the exact objects in exile (CR 603.7, 603.7c, 400.7). A copy of the game maps them with the ability.
/// </summary>
internal static class YourNextEndStep
{
    internal static void DamageForStillExiled(EffectContext context, IEnumerable<Card> exiled, int perCard)
    {
        var resolution = context.Resolution;
        var triggers = ResolvingGame.Triggers(resolution, null)
            ?? throw new InvalidOperationException("Creating a delayed trigger requires a resolving game.");
        var source = context.SourceCard
            ?? throw new InvalidOperationException("A delayed trigger needs the card of its source.");
        var program = new TriggerProgram.YourNextEndStepStillExiledProgram(LogicalClockScope.Current.NextTimestamp(),
            $"Deal {perCard} damage to each opponent for each of those cards still exiled", perCard);
        var operands = DelayedObjectOperands.Capture(resolution, source, About.Objects(exiled));
        triggers.RegisterDelayed(program.Build(operands, context.Controller, identity: null));
    }

    // CR 608.2h: the cards are counted now; one that left exile is a new object, so it is not counted (CR 400.7).
    // CR 120.4: one damage event, with one amount for each opponent.
    internal static ValueTask DealForStillExiled(About about, ResolutionContext ctx, int perCard)
    {
        var still = about.StillThere.Count(card => card.Zone == ZoneType.Exile);
        return new EffectDef.DealDamage(DamagedPlayers.Opponents, QuantityDef.Of(still * perCard))
            .Resolve(new EffectContext(ctx, ctx.SourceCard));
    }
}
