using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Costs;

/// <summary>CR 701.4 — the shared cast and resolution payment for beholding one object.</summary>
public sealed class BeholdAdditionalCost(BeholdQuality quality) : CostWithSource, IAdditionalCost, ICost, IChooseCardsCost, IRecordsPaidObjects
{
    private BeholdResult? _nomination;

    public BeholdAdditionalCost(CardSubtype subtype) : this(new BeholdQuality(subtype)) { }

    public CardSubtype Subtype => quality.Subtype;
    public string Description => quality.Description;
    public int CardCount => 1;
    public BotIntent ChoiceIntent => BotIntent.None;
    public IReadOnlyList<ICard>? ChosenCards { get; private set; }
    public ICard? Beheld { get; private set; }
    public BeholdResult? Result { get; private set; }
    ObjectCostAction IRecordsPaidObjects.PaidAction => ObjectCostAction.Behold;
    ImmutableArray<PaidObject> IRecordsPaidObjects.PaidObjects => _paidObjects;
    private ImmutableArray<PaidObject> _paidObjects;

    // CR 701.4a, 400.7: an ability's source can be a new card in its owner's hand.
    internal bool IsResolutionOffer { get; init; }
    private ICard? CastSpell => IsResolutionOffer ? null : CostSource;

    public bool CanPay(Player caster) => CanPayToCast(caster, null);

    public bool CanPayToCast(Player caster, ICard? spell) =>
        caster != null && Behold.Eligible(caster, quality, spell ?? CastSpell).Any();

    // The neutral bot picker takes a battlefield object first, keeping its hand private.
    public IReadOnlyList<ICard> EligibleCards(Player player) => Behold.Eligible(player, quality, CastSpell).ToArray();

    public void ChooseCards(IReadOnlyList<ICard>? chosen)
    {
        ChosenCards = chosen?.ToArray();
        _nomination = ChosenCards is [Card card] ? Behold.Nominate(card, quality) : null;
        Beheld = null;
        Result = null;
    }

    public bool Pay(Player caster) => TryBehold(caster);

    private bool TryBehold(Player caster)
    {
        Beheld = null;
        Result = null;
        _paidObjects = [];
        if (caster is null) return false;
        // A caller without a chooser can pay when there is exactly one possibility.
        if (ChosenCards is null && EligibleCards(caster) is [var only]) ChooseCards([only]);
        if (ChosenCards is not [Card card] || _nomination is not { } selected) return false;
        var paid = CastSpell is not null ? new PaidObject(selected.Object, PaidObjectView.Of(card)) : null;
        if (!Behold.Commit(caster, card, selected, CastSpell)) return false;

        if (paid is not null) _paidObjects = [paid];
        Beheld = card;
        Result = selected;
        return true;
    }

    void ICost.Pay(Player player)
    {
        if (!TryBehold(player)) throw new CastCancelledException();
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => false;
}
