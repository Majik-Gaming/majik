using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Public facts of the proposed block or damage, before the move (CR 509.1, 510.2, 603.10a).
/// The hits are the amounts left after prevention and replacement, not the assigned damage.</summary>
internal readonly record struct DepartureExchange(List<CombatExchangeForecast.Hit>? Hits = null,
    IReadOnlyList<BlockerDeclaration>? Blocks = null, Permanent? Blocker = null)
{
    internal bool Blocking(Permanent card)
    {
        if (card == Blocker || card.IsBlocking()) return true;
        if (Blocks is not null)
            for (var i = 0; i < Blocks.Count; i++)
                if (Blocks[i].Blocker == card) return true;
        return false;
    }

    internal long Damage(Permanent card, Permanent? dealer)
    {
        long total = 0;
        if (Hits is not null)
            foreach (var hit in Hits)
                if (hit.Recipient == card && (dealer is null || hit.Source == dealer)) total += hit.Amount;
        return total;
    }
}

/// <summary>The visible state of a proposed departure. Predictable live conditions must hold both
/// before the batch and with its departing permanents gone (CR 603.4, 603.10a).</summary>
internal readonly struct DepartureConditions(Permanent? first, Permanent? second, IReadOnlyList<Permanent>? batch,
    int before, int through, DepartureExchange exchange)
{
    private static readonly TargetSpec DescribedCreature = TargetSpec.Creature();

    internal static bool Forecasts(TriggeredAbilityDef? frame) => frame?.When switch
    {
        TriggerDef.ObjectLeaves => Supports(frame.If),
        TriggerDef.DiesSelf or TriggerDef.LeavesSelf or TriggerDef.EntersOrDiesSelf =>
            frame.If is { } condition && Supports(condition),
        _ => false,
    };

    private static bool Supports(ConditionDef? condition) => condition switch
    {
        null or ConditionDef.DepartingPermanent or ConditionDef.DamageToDepartingPermanent
            or ConditionDef.PlayerCount or ConditionDef.YouControl
            or ConditionDef.DepartedWithout { Fact: ConditionDef.DepartureFact.Blocking } => true,
        ConditionDef.GraveyardCount { Comparison: ConditionDef.CountComparison.ACard or ConditionDef.CountComparison.AtLeast } => true,
        ConditionDef.Joined joined => Supports(joined.Left) && Supports(joined.Right),
        _ => false,
    };

    internal static bool Names(TriggerDef trigger, Permanent source, Player watcher, Permanent card) => trigger switch
    {
        TriggerDef.ObjectLeaves named => named.NamesLeaving(card, source, card.Owner, card.Controller, watcher,
            named.Host is null || source.AttachedTo == card),
        TriggerDef.DiesSelf or TriggerDef.EntersOrDiesSelf or TriggerDef.LeavesSelf => source == card,
        _ => false,
    };

    internal bool MatchesNamed(TriggeredAbilityDef frame, Permanent source, Player watcher, Permanent card, ZoneType zone)
    {
        var named = frame.When as TriggerDef.ObjectLeaves;
        if (named is not null && !named.LeavesFor(zone)) return false;
        if (frame.When is TriggerDef.DiesSelf or TriggerDef.EntersOrDiesSelf && zone != ZoneType.Graveyard) return false;

        var namedPlayer = named is { NamesPlayer: true }
            ? named.GraveyardOf == TriggerPlayer.APlayer ? card.Owner : card.Controller : null;
        if (!Holds(frame.If, source, watcher, card, namedPlayer, after: false)) return false;
        return frame.If is not (ConditionDef.YouControl or ConditionDef.Joined)
            || Holds(frame.If, source, watcher, card, namedPlayer, after: true);
    }

    private bool Holds(ConditionDef? condition, Permanent source, Player watcher, Permanent card, Player? named, bool after) =>
        condition switch
        {
            null => true,
            ConditionDef.DepartingPermanent permanent => permanent.Matches(card, card.Ref),
            ConditionDef.DepartedWithout { Fact: ConditionDef.DepartureFact.Blocking } => !exchange.Blocking(card),
            ConditionDef.DamageToDepartingPermanent damage => damage.Matches(watcher, card.Ref, source.Ref,
                exchange.Damage(card, damage.Dealer is null ? null : source)),
            ConditionDef.PlayerCount players => players.Meets(watcher, named, watcher.Game?.Players),
            ConditionDef.GraveyardCount graveyard => graveyard.Meets(new LiveScope(source, watcher, source.ActiveEffects)),
            ConditionDef.YouControl controls => Controls(controls.Filter, source, watcher, after),
            ConditionDef.Joined joined => Holds(joined.Left, source, watcher, card, named, after) == joined.Either
                ? joined.Either : Holds(joined.Right, source, watcher, card, named, after),
            _ => false,
        };

    private bool Controls(ObjectFilter filter, Permanent source, Player watcher, bool after)
    {
        var scope = new LiveScope(source, watcher, source.ActiveEffects);
        foreach (var entry in watcher.Zones.Battlefield.CardsView)
            if (entry is Permanent permanent && permanent.IsPresentOnBattlefield
                && !Leaves(permanent, after) && LiveDefinition.Matches(filter, scope, permanent)) return true;
        return false;
    }

    internal bool Leaves(Permanent card, bool after)
    {
        if (batch is null) return after && (card == first || card == second);
        var end = after ? through : before;
        for (var i = 0; i < end; i++)
            if (batch[i] == card) return true;
        return false;
    }

    // This forecast is for the mandatory, unrestricted creature target. Use the same
    // targetability rule as announcement and exclude every permanent in the outgoing batch.
    internal double HarmfulTarget(DepartureForecast departure, TargetSpec target, int shrink,
        EffectDef.PutCounters? placement = null)
    {
        if (target != TargetSpec.CreaturePermanent && target != DescribedCreature) return 0;
        if (departure.Watcher.Game is not { } game) return 0;
        var best = double.NegativeInfinity;
        foreach (var player in game.Players)
        {
            var hostile = ContextOpponents.AreOpposed(departure.Watcher, player);
            foreach (var entry in player.Zones.Battlefield.CardsView)
            {
                if (entry is not Permanent creature || !creature.IsPresentOnBattlefield || Leaves(creature, after: true)
                    || !creature.IsEffectivelyCreature() || !Rules.Targetability.CanTarget(creature, departure.Watcher, departure.Source))
                    continue;
                if (placement is not null && !CounterPlacementWorth.CanPut(creature, departure.Watcher, placement))
                {
                    best = Math.Max(best, 0);
                    continue;
                }
                var lethal = SacrificeGain.ShrinksToDeath(creature, shrink);
                best = Math.Max(best, (hostile ? 1 : -1) * (lethal ? 4 : Math.Min(shrink, 2)));
            }
        }
        if (double.IsNegativeInfinity(best) || departure.Optional && best < 0) return 0;
        return best;
    }
}
