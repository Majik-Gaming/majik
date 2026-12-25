using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>
/// CR 601.2 / 734.1 — where a card was before an attempt to cast (or play) it
/// began, so a cancelled or illegal attempt is reversed: the same card object,
/// at the same position of the same zone. The one reversal every cast uses,
/// whatever face it is cast as: <see cref="SpellCastFlow"/> for its own steps,
/// and a dispatcher that asks questions before calling it.
/// <para>
/// A split half or an adventure is the card itself read as that face
/// (<see cref="Card.CastFace"/>, cleared as the cast ends). A modal
/// double-faced card's back face is a separate object that stands in for it
/// (<see cref="StandIn"/>), which the same checkpoint removes on reversal.
/// </para>
/// </summary>
internal sealed class CastCheckpoint
{
    private readonly Card? _card;
    private readonly Zone? _zone;
    private readonly int _index;
    private readonly Card.BeforeCast? _before;
    private readonly ObjectRef? _offeredExile;
    private Card? _face;
    private ObjectRef? _offeredFace;

    private CastCheckpoint(ICard card, ObjectRef? offeredExile)
    {
        _card = card as Card;
        _offeredExile = offeredExile;
        // No cast starts on the stack or the battlefield: a command naming a
        // card there has nothing to reverse.
        _zone = _card?.HeldBy as Zone is { Type: not (ZoneType.Stack or ZoneType.Battlefield) } held ? held : null;
        _index = _zone?.CardsView.TakeWhile(c => !ReferenceEquals(c, card)).Count() ?? 0;
        _before = _card is { Zone: not (ZoneType.Stack or ZoneType.Battlefield) } ? _card.RememberBeforeCast() : null;
    }

    public static CastCheckpoint Of(ICard card, ObjectRef? offeredExile = null) => new(card, offeredExile);

    private Card? CurrentCard => _face ?? _card;

    // CR 400.7, 712.6a. A back-face stand-in is the card in exile during
    // its cast. Check its identity as well as the front it stands for.
    private bool HoldsOfferedExile => _offeredExile is not { } expected
        || CurrentCard is { Zone: ZoneType.Exile, HasLeftTheGame: false } card
        && _card?.Ref == expected
        && (_face is null || card.Ref == _offeredFace);

    internal bool CanCastOfferedExile => HoldsOfferedExile
        && (_offeredExile is null || CurrentCard is { IsExiledFaceDown: false });

    internal void RequireOfferedExile()
    {
        if (!CanCastOfferedExile)
            throw new InvalidOperationException("The offered card is no longer the same face-up object in exile (CR 400.7, 608.2g).");
    }

    /// <summary>CR 712.3 — the attempt is made with <paramref name="face"/>, an
    /// object built for the card's back face, in the card's place.</summary>
    public void StandIn(Card face)
    {
        _face = face;
        ZoneService.StandInFace(_card!, face);
        if (_offeredExile is not null) _offeredFace = face.Ref;
    }

    /// <summary>CR 712.6a, 734.1. Give back the physical front if the proposal
    /// never reached the journal or returned the stand-in without moving it.
    /// Once the front is back, later cleanup leaves its current position and
    /// identity alone (CR 701.20d).</summary>
    public bool ReverseStandIn()
    {
        if (!HoldsOfferedExile || _face is not { } face || _zone is null || !ReferenceEquals(face.HeldBy, _zone))
            return false;
        ZoneService.RemoveStandInFace(face, _zone, _index);
        _card!.ForgetReversedCast(_before!);
        return true;
    }

    /// <summary>
    /// The attempt is over without the spell on the stack. A card that was
    /// moved to the stack has already been moved back by the cast flow; this
    /// puts it back at its position and gives back what the back face stood in
    /// for. A replacement incarnation keeps its identity and location.
    /// </summary>
    public void Reverse()
    {
        if (_card is null || _before is not { } before) return;
        if (!HoldsOfferedExile)
        {
            // An awaited cost can leave cast data on a replacement incarnation.
            // Preserve the current object and its permissions (CR 400.7, 734.1).
            if (CurrentCard is { Zone: not (ZoneType.Stack or ZoneType.Battlefield) } current)
                current.ForgetCastAttempt();
            return;
        }
        if (_zone is null)
        {
            // Held by no zone list (a card set up by a test): nothing to put back.
            if (_card.Zone is not (ZoneType.Stack or ZoneType.Battlefield)) _card.ForgetReversedCast(before);
            return;
        }
        if (ReverseStandIn()) return;
        // A cast from a back-face object itself: the move back made it the
        // card it stood for (CR 712.6a).
        var card = ReferenceEquals(_card.HeldBy, _zone) ? _card : ZoneService.StandsFor(_card);
        if (card is null || !ReferenceEquals(card.HeldBy, _zone)) return;
        _zone.RemoveCard(card);
        card.ReturnFromAside(_zone, _index);
        card.ForgetReversedCast(before);
    }
}
