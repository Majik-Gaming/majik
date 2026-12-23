using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 702.168 — Cloak. The cloak keyword action, printed on cards such as
/// Cryptic Coat:
/// <blockquote>
///   To cloak a card, put it onto the battlefield face down as a 2/2
///   creature with ward {2}. Turn it face up any time for its mana cost if
///   it's a creature card.
/// </blockquote>
///
/// <para>
/// <b>Relationship to Manifest (CR 701.31).</b> Cloak is the near-twin of
/// manifest: both put a card onto the battlefield face down as a 2/2 that
/// can be turned face up for its mana cost if it's a creature card
/// (CR 708.6). The single difference is that the <em>cloaked</em>
/// permanent additionally has <b>ward {2}</b> (CR 702.168a) — an ability
/// it has by virtue of being cloaked, distinct from the underlying card's
/// printed (and CR-708.2-hidden) abilities. So this primitive builds the
/// shared face-down wrapper via
/// <see cref="ManifestEffect.ManifestCard"/> and then layers the cloak
/// ward {2} onto it, flagged as face-down-intrinsic so it survives the
/// CR 708.2 ability suppression (see
/// <see cref="Permanent.MarkFaceDownIntrinsicAbility"/>).
/// </para>
///
/// <para>
/// <b>Ward modelling.</b> Ward is currently a marker keyword across the
/// engine (the <see cref="Majik.Core.Keywords.WardEffect"/> trigger
/// primitive exists as a stand-alone check but is not yet wired into the
/// spell-resolution path — same treatment as Kappa Cannoneer / Lavaspur
/// Boots and the rest of the ward cards). The cloak ward is the same
/// parameterised <see cref="KeywordAbility"/>("Ward", arg: 2) marker the
/// resolution-path consultation will read once that wiring lands.
/// </para>
///
/// <para>
/// <b>Empty library.</b> Clean no-op — mirrors manifest / manifest dread /
/// Scry / Mill (no empty-library loss is stamped here; that's the
/// draw-from-empty SBA's job).
/// </para>
/// </summary>
public static class CloakEffect
{
    /// <summary>CR 702.168a — a cloaked permanent has ward {2}.</summary>
    public const int CloakWardAmount = 2;

    /// <summary>
    /// CR 701.58 — cloak the top card of <paramref name="controller"/>'s
    /// library. Routes zone moves through <paramref name="zones"/> when
    /// supplied so ETB triggers / replacement effects fire; otherwise falls
    /// back to raw-zone moves. Returns the face-down permanent, or null when the
    /// library was empty.
    /// </summary>
    public static Permanent? Cloak(Player controller, ZoneService? zones = null)
    {
        if (controller is null) throw new ArgumentNullException(nameof(controller));

        // Top of library = index 0 (matches Fx.LookAtTopN). Peek one.
        var top = Fx.LookAtTopN(controller, 1);
        if (top.Count == 0) return null;

        return CloakCard(controller, top[0], zones);
    }

    /// <summary>
    /// CR 701.58a — cloak <paramref name="card"/> under <paramref name="controller"/>: manifest it, with ward {2}
    /// while it is face down. Exposed for callers (Cryptic Coat) that cloak a specific card and then attach to the
    /// resulting permanent.
    /// </summary>
    public static Permanent CloakCard(
        Player controller,
        ICard card,
        ZoneService? zones)
    {
        if (controller is null) throw new ArgumentNullException(nameof(controller));
        if (card is null) throw new ArgumentNullException(nameof(card));

        var cloaked = ManifestEffect.ManifestCard(controller, card, zones);
        GiveWard(cloaked);
        return cloaked;
    }

    // CR 702.168a — flagged as face-down-intrinsic, so it is what the face-down permanent has while the card's own
    // abilities are hidden (CR 708.2), and it ends with being face down.
    internal static void GiveWard(Permanent faceDown)
    {
        var cloakWard = new KeywordAbility(
            "Ward", faceDown, (faceDown.Controller ?? faceDown.Owner)!, arg: CloakWardAmount);
        faceDown.AddAbility(cloakWard);
        faceDown.MarkFaceDownIntrinsicAbility(cloakWard);
    }
}
