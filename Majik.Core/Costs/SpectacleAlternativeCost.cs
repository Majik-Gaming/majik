using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.137 — Spectacle. "You may cast this spell for its spectacle cost
/// rather than its mana cost if an opponent lost life this turn."
///
/// Eligibility (CR 702.137a):
///   • The caster may cast the card from where it is. Spectacle gives no
///     permission of its own and asks nothing of the zone or of the owner
///     (CastFrom judges that, CR 601.3).
///   • At least one of the supplied <see cref="_opponents"/> has
///     <see cref="Player.LifeLostThisTurn"/> &gt; 0 at announce time
///     (CR 702.137a checks the condition only as part of casting; once
///     legal, the cost lock-in survives a later life-gain — see
///     <see cref="SpellCastFlow"/> which calls <see cref="CanCastFor"/>
///     exactly once during cost determination).
///
/// No post-resolution side-effect; the card goes to the graveyard normally
/// like any instant/sorcery.
/// </summary>
public sealed class SpectacleAlternativeCost : IAlternativeCost
{
    private readonly IReadOnlyList<Player> _opponents;

    /// <summary>The players whose life loss opens this cost.</summary>
    internal IReadOnlyList<Player> Opponents => _opponents;

    public string Description => $"Spectacle {AlternativeManaCost}";

    /// <summary>The spectacle cost (e.g. {R} for Skewer the Critics).</summary>
    public ManaCost AlternativeManaCost { get; }

    /// <param name="spectacleCost">The alternative cost printed after the
    /// "Spectacle" keyword (e.g. <c>ManaCost.Parse("R")</c> for Skewer).</param>
    /// <param name="opponents">The caster's opponents — checked at cast
    /// time for any non-zero <see cref="Player.LifeLostThisTurn"/>. The
    /// caster is intentionally excluded; spectacle does not key on the
    /// caster's own life loss (CR 702.137a — "an opponent").</param>
    public SpectacleAlternativeCost(ManaCost spectacleCost, IReadOnlyList<Player> opponents)
    {
        AlternativeManaCost = spectacleCost ?? throw new ArgumentNullException(nameof(spectacleCost));
        _opponents = opponents ?? throw new ArgumentNullException(nameof(opponents));
    }

    /// <summary>
    /// Legal iff any opponent of the caster has lost life this turn
    /// (CR 702.137a), including a historical loss by a player on the opposing side (CR 800.4i).
    /// </summary>
    public bool CanCastFor(ICard card, Player caster) => ConditionsHold(card, caster);

    public bool ConditionsHold(ICard card, Player caster)
    {
        foreach (var opp in _opponents)
        {
            if (!ContextOpponents.AreOpposed(caster, opp)) continue;
            if (opp.LifeLostThisTurn > 0) return true;
        }
        return false;
    }

    /// <summary>No-op: spectacle has no post-resolution side-effect; the
    /// card resolves like any other instant/sorcery (graveyard via the
    /// engine's normal disposition).</summary>
    public void OnResolved(ICard card, Player caster)
    {
        // intentionally empty (CR 702.137 imposes no resolution hook)
    }
}
