using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>A public observation before a choice. A null result means the amount is not available from this view.</summary>
internal static class AmountForecast
{
    internal static int? OnFiring(QuantityDef amount, TriggeredAbility firing) =>
        amount.ForecastFromFiring(firing);

    internal static double? ForTriggerOrdering(ITriggeredAbility trigger)
    {
        if (trigger is TriggeredAbility { DefinedEffect: EffectDef.PutCountedCounters
            { Who: Affected.ThisObject, Counter: var counter, Count: QuantityDef.TriggeringEventAmount amount } } firing
            && counter == CounterType.PlusOnePlusOne)
        {
            if (firing.Source is not Permanent { IsPresentOnBattlefield: true } source || source.Ref != firing.SourceObject)
                return 0;
            var count = OnFiring(amount, firing) ?? 0;
            return ContextOpponents.AreOpposed(firing.Controller, source.Controller) ? -count : count;
        }
        return ExilesItsOwnGraveyardSource(trigger) ? -1 : TokenTriggerValue.Of(trigger);
    }

    // CR 603.4: the condition fails for other firings of this object once it exiles itself.
    internal static bool ExilesItsOwnGraveyardSource(ITriggeredAbility trigger) =>
        trigger is TriggeredAbility { DefinedEffect: EffectDef.ExileSourceFromGraveyard };

    internal static int? For(QuantityDef amount, Player you, Card? spell = null, Permanent? source = null,
        bool sacrificesSource = false)
    {
        if (amount.Printed is { } printed) return printed;
        if (amount is QuantityDef.SourcePower or QuantityDef.SourceToughness && source is { IsPresentOnBattlefield: true })
        {
            var body = source.CurrentCreatureBody();
            return (amount is QuantityDef.SourcePower ? body.Power : body.Toughness) ?? 0;
        }
        if (amount is QuantityDef.Scaled scaled)
            return checked(For(scaled.Inner, you, spell, source, sacrificesSource) * scaled.Multiplier);
        if (amount is QuantityDef.Negated negated)
            return checked(-For(negated.Inner, you, spell, source, sacrificesSource));
        // The card the spell's cost would exile is the one a bot gives up first (CR 601.2h).
        if (amount is QuantityDef.ExiledCardPower)
            return GraveyardExileCostPolicy.LeastValuableFirst(you.Zones.Graveyard.GetCards()
                    .Where(card => !ReferenceEquals(card, spell) && CurrentCharacteristics.HasType(card, Cards.Types.CardType.Creature)))
                is [var first, ..] ? Math.Max(0, Costs.PaidObjectView.PowerOf((Card)first)) : 0;
        if (amount is QuantityDef.InView { Expression: Quantity.Constant number }) return number.Value;
        if (amount is QuantityDef.InView life && life.Expression == Quantity.YourLife) return you.LifeTotal;
        if (amount is QuantityDef.InView { Expression: Quantity.Sum sum } both)
            return For(both with { Expression = sum.A }, you, spell, source, sacrificesSource)
                + For(both with { Expression = sum.B }, you, spell, source, sacrificesSource);
        if (amount is not QuantityDef.InView view)
            return amount.CanReadForPlayer && !sacrificesSource ? amount.For(you) : null;

        var expression = view.Expression;
        if (SelectorOf(expression) is not ZoneSelector zone
            || zone is not ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard }
                && zone is not ZoneSelector { Zone: ZoneType.Hand, Filter: ObjectFilter.OwnedByTheController }
            || source is null && !view.CanReadForPlayer) return null;
        var scope = new LiveScope(source, you, you.Game?.Services.Effects)
        {
            // CR 601.2a: only a card on its way to the stack has left its zone. A source in play counts itself.
            ProposedSpell = spell is Permanent { IsPresentOnBattlefield: true } ? null : spell,
            CountingSpell = spell is not null && view.CountsNamedGraveyardCards ? CardNames.Current(spell) : default,
        };
        var remove = 0;
        if (sacrificesSource && source is not null)
        {
            // The priced object cannot contribute on the battlefield. A graveyard receipt depends on the actual move.
            if (zone.Zone == ZoneType.Graveyard) return null;
            if (zone is ZoneSelector { Zone: ZoneType.Battlefield } && source.IsPresentOnBattlefield
                && LiveDefinition.Matches(zone.Filter, scope, source))
            {
                if (expression is not Quantity.CountOf) return null;
                remove = 1;
            }
        }
        return LiveDefinition.Evaluate(expression, scope) - remove;
    }

    private static Selector? SelectorOf(Quantity expression) => expression switch
    {
        Quantity.CountOf count => count.Selector,
        Quantity.GreatestPowerOf greatest => greatest.Selector,
        Quantity.GreatestManaValueOf greatest => greatest.Selector,
        Quantity.BasicLandTypesOf types => types.Selector,
        Quantity.CardTypesOf types => types.Selector,
        Quantity.ManaValuesOf values => values.Selector,
        Quantity.DistinctOf distinct => distinct.Selector,
        _ => null,
    };

    /// <summary>What an instruction of <paramref name="source"/> counts for its tokens after its costs (CR 608.2h).</summary>
    internal static int? ForTokenBatch(QuantityDef count, Player you, ICard? source, Func<Permanent, bool>? givesUp)
    {
        var permanent = source as Permanent;
        if (givesUp is not null && permanent is null) return null;
        // A source that is given up can only add to a graveyard, so the cards already there are the least it finds.
        var leaves = permanent is not null && givesUp?.Invoke(permanent) == true
            && !((count is QuantityDef.Scaled scaled ? scaled.Inner : count) is QuantityDef.InView view
                && SelectorOf(view.Expression) is ZoneSelector { Zone: ZoneType.Graveyard });
        return For(count, you, source as Card, permanent, leaves);
    }

    internal static bool TokenBatchMightMakeTokens(QuantityDef count, Game.SpellEmptinessProbe probe) =>
        For(count, probe.Caster, probe.Spell) is null or > 0;
}
