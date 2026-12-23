using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 701.40 — Manifest. Printed on cards such as Reality Shift:
/// <blockquote>
///   That player puts the top card of their library onto the
///   battlefield face down as a 2/2 creature. If it's a creature card,
///   it can be turned face up any time for its mana cost.
/// </blockquote>
///
/// <para>
/// Manifest is the single-card sibling of manifest dread (CR 701.59,
/// <see cref="ManifestDreadEffect"/>): no "look at the top two / one to
/// the graveyard" step — the controller simply puts the top card of
/// their library onto the battlefield face down as a 2/2.
/// </para>
///
/// <para>
/// <b>Face-down primitive.</b> Manifested cards become
/// <see cref="ManifestedCreature"/> wrappers — 2/2 face-down creatures
/// that keep a reference to the underlying card. If the underlying card
/// is a creature, its controller may turn it face up any time they have
/// priority for its mana cost (CR 701.40b), a special action that uses no
/// stack (CR 116.2b, <see cref="Majik.Core.Game.TurnFaceUp"/>), not an
/// ability the wrapper has. This is the same wrapper + turn-face-up
/// shape manifest dread already ships — only the library-look step
/// differs, so the wrapper-construction logic is shared via
/// <see cref="Wrap"/>.
/// </para>
///
/// <para>
/// <b>Empty library.</b> Clean no-op — the effect just does nothing,
/// mirroring how manifest dread / Scry / Mill handle empty libraries
/// (no empty-library loss is stamped here; that is the draw-from-empty
/// SBA's job, not manifest's).
/// </para>
/// </summary>
public static class ManifestEffect
{
    /// <summary>
    /// CR 701.40 — <paramref name="controller"/> manifests the top card
    /// of their library. Routes zone moves through
    /// <paramref name="zones"/> when supplied so ETB triggers and
    /// replacement effects fire; otherwise falls back to raw-zone moves.
    /// Returns the face-down permanent, or null when the
    /// controller's library was empty.
    /// </summary>
    public static Permanent? Resolve(Player controller, ZoneService? zones = null)
    {
        if (controller is null) throw new ArgumentNullException(nameof(controller));

        // Top of library = index 0 (matches Fx.LookAtTopN). Peek one.
        var top = Fx.LookAtTopN(controller, 1);
        if (top.Count == 0) return null;

        return ManifestCard(controller, top[0], zones);
    }

    /// <summary>Manifest the top card through the awaited entry transaction, including CR 616.1 choices.</summary>
    internal static ValueTask ResolveAsync(Player controller, ResolutionContext context, ZoneService? zones = null)
    {
        var top = Fx.LookAtTopN(controller, 1);
        if (top.Count == 0) return ValueTask.CompletedTask;

        var card = top[0];
        zones ??= ZoneServiceRegistry.Get(controller) ?? Majik.Core.Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.PutNewObjectOntoBattlefieldAsync(Wrap(controller, card), controller, context,
            card.Zone, entersTapped: false, auraEntry: null, static _ => { });
    }

    /// <summary>
    /// Shared synchronous entry for manifest (CR 701.40) and manifest
    /// dread (CR 701.59) and cloak (CR 701.58): put <paramref name="card"/> onto
    /// <paramref name="controller"/>'s battlefield as a face-down 2/2 creature.
    /// A creature card is that permanent itself, which its controller may turn
    /// face up for its mana cost as a special action (CR 116.2b, 701.40b); any
    /// other card is stood for by a <see cref="ManifestedCreature"/>. Returns
    /// that permanent.
    /// </summary>
    internal static Permanent ManifestCard(
        Player controller,
        ICard card,
        ZoneService? zones,
        bool cloaked = false)
    {
        // CR 701.40a, 614.12. Replacements see the face-down entrant. The
        // zone service moves its card once the destination is settled.
        var wrapper = Wrap(controller, card, cloaked);
        var from = card.Zone;
        ZoneService.PutNewObjectOntoBattlefield(wrapper, controller, zones, from);
        return card is Permanent { IsFaceDown: true, Zone: ZoneType.Battlefield } itself ? itself : wrapper;
    }

    private static ManifestedCreature Wrap(Player controller, ICard card, bool cloaked = false)
    {
        var wrapper = new ManifestedCreature(card) { IsCloaked = cloaked };
        wrapper.SetOwner(card.Owner ?? controller);
        wrapper.SetController(controller);
        if (cloaked) CloakEffect.GiveWard(wrapper);
        return wrapper;
    }
}
