using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 107.2, 208.3, 605.3b, 608.2h. Read the greatest effective power among the present entrants after paying the tap cost.</summary>
internal sealed record RecentEntrantPowerTapOutput(Permanent Source, Quantity.GreatestPowerOf Amount, ManaColor Type)
    : PostCostManaRead(Source, ((ZoneSelector)Amount.Selector).Filter)
{
    internal override CharacteristicSet Characteristics => Amount.Reads;
    protected override ManaCost PreviewFallback => ManaCost.Zero;

    internal bool CanRise => (Source.Controller ?? Source.Owner)?.Game?.Services.TurnState.PermanentsEnteredThisTurn.Count > 0;

    protected override ManaCost? Read(Player controller, ManaPaymentState? after)
    {
        if (after?.CharacteristicView(Sublayer.PtSwitch, needsBoardFacts: true) is not { } projected)
            return LiveMaximum(controller, after?.Unavailable);

        var history = controller.Game?.Services.TurnState;
        if (history is null || Filter is not ObjectFilter.And(var now, ObjectFilter.EnteredThisTurn)) return ManaCost.Zero;
        var view = projected.View;
        var scope = new EffectScope(view, Source.Ref, controller.Ref);
        var greatest = 0;
        foreach (var index in view.Board.IndexesIn(ZoneType.Battlefield))
        {
            var reference = view.Board.Objects[index].Ref;
            // CR 400.7. Projected payments can remove an object or change its characteristics; entry is the public fact about its identity.
            if (!history.DidEnterThisTurn(reference)) continue;
            var match = projected.Matches(now, scope, index);
            if (match == false) continue;
            if (match is null || !projected.IsKnown(index, CharacteristicSet.Types | CharacteristicSet.Power))
                return after.KeepsLiveCharacteristics(Source, Characteristics)
                    ? LiveMaximum(controller, after.Unavailable) : null;
            var row = view.Row(index);
            if (row.Types.Contains(CardType.Creature) && row.Power is { } power) greatest = Math.Max(greatest, power);
        }
        return Of(greatest);
    }

    private ManaCost LiveMaximum(Player controller, IReadOnlySet<ICard>? unavailable) => Of(Math.Max(0,
        LiveDefinition.GreatestPower((ZoneSelector)Amount.Selector, new LiveScope(Source, controller, Source.ActiveEffects), unavailable) ?? 0));

    private ManaCost Of(int amount) => amount == 0 ? ManaCost.Zero : ManaCost.OfType(Type, amount);
}
