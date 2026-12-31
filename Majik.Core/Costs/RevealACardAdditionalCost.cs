using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 601.2h, 701.20a: reveal the nominated hand card for the lifetime of this cast.</summary>
internal sealed class RevealACardAdditionalCost(string description, Func<ICard, bool> matches)
    : CostWithSource, IAdditionalCost, IChooseCardsCost, IRecordsPaidObjects
{
    private ObjectRef? _nomination;
    public string Description => description;
    public int CardCount => 1;
    public BotIntent ChoiceIntent => BotIntent.None;
    public IReadOnlyList<ICard>? ChosenCards { get; private set; }
    public ObjectCostAction PaidAction => ObjectCostAction.Reveal;
    public System.Collections.Immutable.ImmutableArray<PaidObject> PaidObjects { get; private set; }

    public void ChooseCards(IReadOnlyList<ICard>? chosen)
    {
        ChosenCards = chosen?.ToArray();
        _nomination = ChosenCards is [Card card] ? card.Ref : null;
    }

    public IReadOnlyList<ICard> EligibleCards(Player player) =>
        AdditionalCostHand.Without(player, CostSource).Where(matches).ToArray();

    public bool CanPay(Player caster) => CanPayToCast(caster, null);

    public bool CanPayToCast(Player caster, ICard? spell) =>
        caster is not null && AdditionalCostHand.Without(caster, spell ?? CostSource).Any(matches);

    public bool Pay(Player caster)
    {
        PaidObjects = [];
        var eligible = EligibleCards(caster);
        var card = ChosenCards is null && eligible is [Card only] ? only
            : ChosenCards is [Card chosen] && chosen.Ref == _nomination && eligible.Contains(chosen) ? chosen : null;
        if (card is null) return false;
        PaidObjects = [new(card.Ref, PaidObjectView.Of(card))];
        HandReveals.ShowPayment(caster, card, CostSource, Description);
        return true;
    }
}
