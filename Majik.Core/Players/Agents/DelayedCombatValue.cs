using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Simulation;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

/// <summary>Departures caused by a declaration, after both combat damage steps (CR 509.3, 511.2, 603.7).</summary>
internal static class DelayedCombatValue
{
    internal static bool MayMatter(Player defender) => defender.Game?.Services.Triggers.HasDelayedCombatForecast == true;

    // The comparison plays the whole combat for each pair, so a wide board is compared only up to this many plans.
    internal const int MostForecasts = 400;

    /// <summary>Improves the blocks that one of these abilities is about. Every other pair keeps the answer of the
    /// ordinary block policy, and costs nothing here.</summary>
    internal static BlockPlan Choose(BlockRequest request, BlockPlan plan) => Choose(request, plan, out _);

    internal static BlockPlan Choose(BlockRequest request, BlockPlan plan, out int forecasts)
    {
        forecasts = 0;
        if (request.Eligible.Count == 0 || request.Attackers.Count == 0 || !MayMatter(request.Defender)) return plan;
        var (named, any) = Concerned(request.Defender);
        if (!any && !request.Attackers.Any(named.Contains) && !request.Eligible.Any(named.Contains)) return plan;

        var best = plan;
        (bool Survives, int Worth)? score = null;
        var played = 0;
        foreach (var attacker in request.Attackers)
        {
            if (played >= MostForecasts) break;
            var all = any || named.Contains(attacker);
            var groups = best.Blockers.Where(pair => pair.Attacker != attacker).ToArray();
            if (groups.Length != best.Blockers.Count
                && (all || best.Blockers.Any(pair => pair.Attacker == attacker && named.Contains(pair.Blocker))))
                Consider(new(groups));
            var busy = groups.Select(pair => pair.Blocker).ToHashSet();
            foreach (var blocker in request.Eligible)
            {
                if (played >= MostForecasts) break;
                if (!all && !named.Contains(blocker) || busy.Contains(blocker) && !BlocksMore(blocker)
                    || !BlockLegality.CanBlock(blocker, attacker, request.Effects)) continue;
                Consider(new([.. groups, new(blocker, attacker)]));
            }
        }
        forecasts = played;
        return best;

        bool BlocksMore(Permanent blocker) =>
            (request.Effects ?? blocker.ActiveEffects)?.BlockingCapacity(blocker) is not 1;

        void Consider(BlockPlan candidate)
        {
            if (request.Check(candidate) is not null) return;
            score ??= Score(plan);
            var next = Score(candidate);
            if (next.CompareTo(score.Value) <= 0) return;
            best = candidate;
            score = next;
        }

        (bool Survives, int Worth) Score(BlockPlan candidate)
        {
            played++;
            var actor = request.Defender;
            var forecast = CombatExchangeForecast.Play(actor, request.Attackers, candidate, priceBlocks: true);
            var harm = new OpponentThreat.Harm(forecast.BlockLifeCost, 0);
            Dictionary<Permanent, int>? commanders = null;
            foreach (var hit in forecast.Hits)
            {
                if (hit.Recipient != actor) continue;
                harm += OpponentThreat.HarmOf(hit.Source, hit.Amount);
                if (actor.Game?.Commanders.IsCommander(hit.Source) == true)
                {
                    commanders ??= [];
                    commanders[hit.Source] = commanders.GetValueOrDefault(hit.Source) + hit.Amount;
                }
            }
            var exchange = forecast.Departures.Sum(creature =>
                SacrificeTradePolicy.GiveUpValue(creature) * (creature.Controller == actor ? -1 : 1));
            return (!harm.Kills(actor) && commanders?.Any(hit => OpponentThreat.CommanderKills(actor, hit.Key, hit.Value)) != true,
                exchange - harm.Life - harm.Poison);
        }
    }

    /// <summary>The creatures whose own block or attack one of these abilities watches: its source, or the creature its
    /// source is attached to. Any is true when one watches every creature.</summary>
    private static (HashSet<Permanent> Named, bool Any) Concerned(Player player)
    {
        var named = new HashSet<Permanent>();
        foreach (var trigger in player.Game!.Services.Triggers.CombatForecastTriggers)
        {
            if (trigger.Source is not Permanent source || trigger.Definition is not { Effect: EffectDef.DelayedObjectAction
                { Timing: TokenFateTiming.EndOfCombat } } frame) continue;
            if (frame.When is TriggerDef.BlockChange { Host: null, PrintedReference: null }) return (named, true);
            named.Add(source);
            if (source.AttachedTo is Permanent host) named.Add(host);
        }
        return (named, false);
    }

    /// <summary>Keeps home a creature that its own attack would destroy or sacrifice, unless the attack wins or the creature
    /// is leaving anyway: a few points of damage are not worth a card (CR 511.2, 603.7).</summary>
    internal static CombatPlan KeepHome(Player you, CombatPlan plan)
    {
        if (plan.Attackers.Count == 0 || !MayMatter(you)) return plan;
        List<AttackerDeclaration>? kept = null;
        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            var attack = plan.Attackers[i];
            if (!SpendsItself(attack)) kept?.Add(attack);
            else if (Wins(attack)) return plan;
            else kept ??= [.. plan.Attackers.Take(i)];
        }
        return kept is null ? plan : plan with { Attackers = kept };

        bool SpendsItself(AttackerDeclaration attack) =>
            CreatureAttacksEvent.DefendingPlayerOf(attack.DefendingPlayerOrPlaneswalker) is { } defender
            && Departures(defender, [attack.Attacker], BlockPlan.None, lossesOnly: true)?.Contains(attack.Attacker) == true
            && !SacrificeSituation.IsDoomed(attack.Attacker);

        bool Wins(AttackerDeclaration attack)
        {
            if (attack.DefendingPlayerOrPlaneswalker is not Player defender) return false;
            return DamageEventCombatRisk.DefeatsThroughBlocks(you, defender, plan.Attackers
                .Where(other => other.DefendingPlayerOrPlaneswalker == (object)defender).Select(other => other.Attacker),
                [.. defender.Zones.Battlefield.CardsView.Creatures().Where(creature => !creature.IsTapped)]);
        }
    }

    internal static HashSet<Permanent>? Departures(Player? player, IReadOnlyList<Permanent> attackers, BlockPlan plan,
        bool lossesOnly = false)
    {
        if (player?.Game?.Services.Triggers is not { HasDelayedCombatForecast: true } manager) return null;
        HashSet<Permanent>? result = null;
        HashSet<Permanent>? attacking = null;
        ILookup<Permanent, BlockerDeclaration>? byBlocker = null;
        ILookup<Permanent, BlockerDeclaration>? byAttacker = null;
        foreach (var trigger in manager.CombatForecastTriggers)
        {
            if (trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || trigger.Definition is not { If: null, Effect: EffectDef.DelayedObjectAction
                    { Timing: TokenFateTiming.EndOfCombat } delay } frame
                || lossesOnly && delay.Action is not (TokenFateAction.Destroy or TokenFateAction.Sacrifice)
                || !trigger.IsActiveFace() || !source.EffectiveAbilities.Contains(trigger)) continue;
            var owner = trigger.Controller;
            switch (frame.When)
            {
                case TriggerDef.AttacksSelf:
                case TriggerDef.AttacksOrBlocksSelf:
                    if ((attacking ??= attackers.ToHashSet()).Contains(source) || frame.When is TriggerDef.AttacksOrBlocksSelf
                        && BlocksBy(source).Any())
                        Remember(source);
                    break;
                case TriggerDef.BlocksCreatureSelf:
                    foreach (var pair in BlocksBy(source)) Remember(pair.Attacker);
                    break;
                case TriggerDef.ObjectAttacks { Host: not null } attack:
                    if (source.AttachedTo is Permanent host && (attacking ??= attackers.ToHashSet()).Contains(host)
                        && attack.Subject.Includes(host, source, owner)
                        && attack.Subject.MatchesFilter(host, source, owner, atDeclaration: true))
                        Remember(host);
                    break;
                case TriggerDef.BlockChange block:
                    var subject = block.Host is null ? block.PrintedReference is null ? null : source : source.AttachedTo as Permanent;
                    if (block.Host is not null && subject is null) break;
                    if (block.Includes(Kind.Blocks))
                        foreach (var pair in subject is null ? plan.Blockers : BlocksBy(subject))
                            Pair(Kind.Blocks, pair.Blocker, pair.Attacker, block);
                    if (block.Includes(Kind.BecomesBlocked))
                        foreach (var pair in subject is null ? plan.Blockers : BlocksOn(subject))
                            Pair(Kind.BecomesBlocked, pair.Attacker, pair.Blocker, block);
                    break;
            }

            void Pair(Kind side, Permanent subject, Permanent other, TriggerDef.BlockChange block)
            {
                if (block.Includes(side) && block.IncludesSubject(subject, source, owner)
                    && block.Subject.MatchesFilter(subject, source, owner, atDeclaration: true)
                    && block.MatchesOpposite(other, source, owner))
                    Remember(block.PerPair && block.NamesPartner(delay) ? other : subject);
            }

            void Remember(Permanent named)
            {
                foreach (var operand in delay.Subjects)
                {
                    var permanent = operand.FromSource(source)
                        ?? (operand.AsAntecedent == Referent.TriggeringPermanent ? named : null);
                    if (permanent is not null && WillLeave(permanent, delay.Action, owner))
                        (result ??= []).Add(permanent);
                }
            }
        }
        return result;

        IEnumerable<BlockerDeclaration> BlocksBy(Permanent creature) =>
            (byBlocker ??= plan.Blockers.ToLookup(pair => pair.Blocker))[creature];

        IEnumerable<BlockerDeclaration> BlocksOn(Permanent creature) =>
            (byAttacker ??= plan.Blockers.ToLookup(pair => pair.Attacker))[creature];
    }

    internal static bool WillLeave(Permanent permanent, TokenFateAction action, Player controller) =>
        action switch
        {
            TokenFateAction.Destroy => !ShieldCounter.SurvivesDestroy(permanent),
            TokenFateAction.Sacrifice => permanent.Controller == controller,
            _ => true,
        };
}
