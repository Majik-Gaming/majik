using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.35a, madness's triggered ability: when the card is exiled as it is
/// discarded, its owner may cast it for its madness cost while the ability
/// resolves (CR 608.2g), and otherwise puts it into their graveyard. The static
/// half, the discard into exile, is applied by the discard funnel
/// (<see cref="Primitives.Fx.DiscardCard"/>).
/// </summary>
[CastsWhileResolving]
internal static class Madness
{
    /// <summary>Queue the trigger for <paramref name="card"/>, just exiled. It waits
    /// for the next time a player would get priority (CR 603.3), which in the
    /// cleanup step is in that step (CR 514.3a).</summary>
    internal static void Trigger(Player player, Card card, ManaCost cost)
    {
        if (player.Game?.Services.Triggers is not { } triggers) return;
        var program = new TriggerProgram.MadnessProgram(
            $"Madness: cast {card.Name} for {cost.ToBraceString()} or put it into your graveyard", cost);
        var operands = new DelayedObjectOperands(card, About.Objects(card), (card.Ref, card.MdfcState?.TransformCount),
            ExpiresAtCleanup: false);
        triggers.EnqueuePending(program.Build(operands, player, identity: null));
    }

    internal static async ValueTask Resolve(About about, ResolutionContext ctx, ManaCost cost)
    {
        // CR 400.7: a card that has left that exile is another object.
        if (about.StillThere.FirstOrDefault() is not { Zone: ZoneType.Exile } card) return;
        var owner = ctx.Controller;
        var exiled = card.Ref;
        if (!owner.HasLost && ctx.Game is { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot })
        {
            var effect = EffectCast.ForMadness(cost).ForExiledObject(exiled);
            if (whyNot(owner, card, effect) is null && await cast(owner, card, effect, ctx.Ct).ConfigureAwait(false))
                return;
        }

        if (card.Ref != exiled) return;
        var zones = owner.Game?.Services.Zones;
        if (zones is null) return;
        var moved = await zones.MoveCardsReportingAsync(
            [new ZoneMove(card, ZoneType.Graveyard) { ExpectedObject = exiled }], ctx).ConfigureAwait(false);
        // CR 400.7k: an ability that looks for the discarded card finds the resulting public object.
        if (moved is [var arrival] && arrival.Result == card.Ref
            && arrival.To is ZoneType.Battlefield or ZoneType.Graveyard or ZoneType.Exile or ZoneType.Stack or ZoneType.Command)
            card.NoteReachedByMadness(exiled);
    }
}
