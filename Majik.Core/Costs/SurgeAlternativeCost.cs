using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 702.117a. Surge is available after the caster or a teammate casts another spell this turn.</summary>
public sealed class SurgeAlternativeCost : PrintedAlternativeCost
{
    private readonly TurnState _turn;

    public SurgeAlternativeCost(ManaCost surgeManaCost, TurnState turnState)
        : base(TurnCastPrice.Of(AlternativePriceKeyword.Surge)!.Price(
            surgeManaCost ?? throw new ArgumentNullException(nameof(surgeManaCost)))) =>
        _turn = turnState ?? throw new ArgumentNullException(nameof(turnState));

    internal bool IsBoundTo(TurnState? turn) => ReferenceEquals(_turn, turn);

    public bool IsLegalInContext(Player caster) => caster is not null
        && TurnCastPrice.Of(Spec.Keyword)!.Opens(null, caster, caster.Game?.Players ?? [], _turn);

    protected override bool KeywordOpens(ICard card, Player caster) => IsLegalInContext(caster);

    public override void OnResolved(ICard card, Player caster)
    {
        if (card is Card concrete) concrete.SetWasCastForSurge(true);
    }
}
