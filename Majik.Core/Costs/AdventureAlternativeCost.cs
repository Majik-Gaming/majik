using Majik.Core.CardData.Adventures;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 715, 720 — an Adventure or an Omen. Cast an adventurer-layout card from hand as its
/// alternative-characteristics (Instant or Sorcery) spell, paying the
/// inset's mana cost INSTEAD of the printed cost (CR 715.3,
/// 715.3a, 720.3). An Omen that resolves is shuffled into its owner's library and gives no permission.
/// An Adventure that resolves is exiled instead of going to the
/// graveyard or the battlefield (CR 715.3d); while it remains in exile
/// the player who cast the adventure may cast the creature from exile for its
/// printed mana cost — modelled via the existing
/// <see cref="Card.RuntimeExileCastAllowedCaster"/> probe surface +
/// <see cref="ExileCastAlternativeCost"/>, same shape Ragavan / Cascade /
/// Suspend already use.
///
/// Legality (see <see cref="CanCastFor"/>):
///   - card carries a non-null <see cref="Card.AdventureSpec"/>
///     (only adventurer cards expose this metadata),
///   - nothing about the zone: the adventure is cast from wherever the card
///     may be cast from (CR 715.3, 601.3), which <c>CastFrom</c> judges,
///   - caster is the card's owner (no opponent-cast permission here;
///     casts from opponent's library via Ragavan etc. take the printed
///     creature path through <see cref="ExileCastAlternativeCost"/>).
///
/// Sorcery-speed gating for sorcery Adventures (CR 117.1 + CR 715.3b —
/// "while on the stack as an Adventure, the spell has only its
/// alternative characteristics") is enforced in
/// <see cref="Majik.Core.Game.SpellCastFlow"/> via
/// <see cref="IsLegalInContext"/> — same pattern Pitch alt-cost uses for
/// its own contextual ("if it's not your turn") gate.
/// </summary>
public sealed class AdventureAlternativeCost : IFaceCastCost
{
    public string Description => $"{Kind} {AlternativeManaCost}";
    public ManaCost AlternativeManaCost => WithoutPayingManaCost ? ManaCost.Zero : _adventureCost;
    private readonly ManaCost _adventureCost;

    /// <summary>The adventure as an effect casts it without paying its mana
    /// cost (CR 118.9a).</summary>
    public bool WithoutPayingManaCost { get; init; }

    /// <summary>Adventure, unless the inset the cost was built from is an Omen.</summary>
    public InsetKind Kind => Spec?.Kind ?? InsetKind.Adventure;

    /// <summary>
    /// CR 715.3d — Adventure spells exile on resolution instead of being
    /// put into their owner's graveyard. Null for an Omen: <see cref="OnResolved"/> marks the card, and the
    /// resolver reads an override before that mark. Engine plumbing: stamped onto
    /// <see cref="Spells.Spell.PostResolutionZoneOverride"/> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> at cast time; consulted
    /// by <see cref="Majik.Core.Services.StackResolver"/> instead of the
    /// printed-type default.
    /// </summary>
    public ZoneType? PostResolutionZone => Kind == InsetKind.Omen ? null : ZoneType.Exile;

    /// <summary>True when the Adventure half is a Sorcery (vs Instant).
    /// Drives the sorcery-speed gate.</summary>
    public bool IsSorcerySpeed { get; }

    public AdventureAlternativeCost(ManaCost adventureCost, bool isSorcerySpeed)
    {
        _adventureCost = adventureCost ?? throw new ArgumentNullException(nameof(adventureCost));
        IsSorcerySpeed = isSorcerySpeed;
    }

    /// <summary>The adventure <paramref name="spec"/> describes, for its
    /// card: its mana cost and timing, and the spell cast.</summary>
    public AdventureAlternativeCost(AdventureSpec spec)
        : this((spec ?? throw new ArgumentNullException(nameof(spec))).ManaCost, spec.IsSorcery)
    {
        Spec = spec;
    }

    /// <summary>The adventure, when the cost was built from one.</summary>
    public AdventureSpec? Spec { get; }

    /// <inheritdoc/>
    public string FaceName => Spec?.Name ?? Kind.ToString();

    /// <summary>
    /// CR 715.3 — the inset spell: the card's <see cref="Card.AdventureSpec"/>
    /// definition, with targets resolved as chosen. A definition's inset face is bound to this card.
    /// </summary>
    public Majik.Core.Game.SpellDefinition? Definition(ICard card, Player caster, Majik.Core.Game.GameContext ctx) =>
        (Spec ?? (card as Card)?.AdventureSpec) switch
        {
            { Face: { Spell: { } spell } face } => spell.ToSpellDefinition(card, face.Printed),
            var adventure => adventure?.BuildDefinition(caster, raw => raw),
        };

    /// <summary>CR 715.3b — on the stack an adventure has only its
    /// alternative characteristics: its name, mana cost and type.</summary>
    public SpellFace? Face(ICard card) => (Spec ?? (card as Card)?.AdventureSpec)?.SpellFace;

    // CR 715.3 — an adventure is cast from any zone its card may be cast from;
    // which zone is CastFrom's question (CR 601.3), not the cost's.
    public bool CanCastFor(ICard card, Player caster) =>
        ConditionsHold(card, caster) && ReferenceEquals(card.Owner, caster);

    // CR 608.2g, 715.3 — an effect's permission can name another player's adventurer card.
    public bool ConditionsHold(ICard card, Player caster) =>
        caster is not null && card is Card { AdventureSpec: not null };

    /// <summary>
    /// CR 117.1 + CR 715.3b — sorcery-speed gate. For Sorcery Adventures
    /// the cast must occur on the caster's turn during a main phase with
    /// an empty stack (the empty-stack/main-phase check is enforced by
    /// the rest of <see cref="Majik.Core.Game.SpellCastFlow"/>; this
    /// hook only enforces the "caster is active player" half — same
    /// shape <see cref="PitchAlternativeCost.IsLegalInContext"/> uses).
    /// Instant Adventures always return true.
    /// </summary>
    public bool IsLegalInContext(Player activePlayer, Majik.Core.StateMachine.StepStateType? currentPhase, bool stackIsEmpty, Player caster)
    {
        if (!IsSorcerySpeed) return true;
        if (!ReferenceEquals(caster, activePlayer)) return false;
        if (currentPhase is { } phase && !phase.IsMain()) return false;
        if (!stackIsEmpty) return false;
        return true;
    }

    public void OnResolved(ICard card, Player caster)
    {
        if (Kind == InsetKind.Omen)
        {
            // CR 720.3, 701.24 — the resolver moves the card to its owner's library and shuffles it.
            (card as Card)?.MarkShuffleIntoLibraryOnResolution();
            return;
        }

        // CR 715.3d — "while [the card] remains exiled, that player may
        // play it." The card is still on the stack here; StackResolver moves
        // it to exile (Spell.PostResolutionZoneOverride) and the permission
        // belongs to the exiled object (CR 400.7), so it is handed to the
        // spell to give as it gets there. The player who cast the Adventure
        // may then cast the creature face through ExileCastAlternativeCost.
        if (card is Card concreteCard)
        {
            concreteCard.GrantExileCastOnceExiled(caster);
        }
    }
}
