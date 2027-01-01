using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Simulation;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

/// <summary>Departures caused by a declaration, after both combat damage steps (CR 509.3, 511.2, 603.7).</summary>
internal static class DelayedCombatValue
{
    internal static bool MayMatter(Player defender) => defender.Game?.Services.Triggers.HasDelayedCombatForecast == true;

    internal static BlockPlan Choose(BlockRequest request, BlockPlan plan)
    {
        if (request.Eligible.Count == 0 || request.Attackers.Count == 0 || !MayMatter(request.Defender)) return plan;
        var best = plan;
        var score = Score(plan);
        foreach (var attacker in request.Attackers)
        {
            var groups = best.Blockers.Where(pair => pair.Attacker != attacker).ToArray();
            if (groups.Length != best.Blockers.Count) Consider(new(groups));
            foreach (var blocker in request.Eligible)
            {
                if (!BlockLegality.CanBlock(blocker, attacker, request.Effects)) continue;
                Consider(new([.. groups, new(blocker, attacker)]));
            }
        }
        return best;

        void Consider(BlockPlan candidate)
        {
            if (request.Check(candidate) is not null) return;
            var next = Score(candidate);
            if (next.CompareTo(score) <= 0) return;
            best = candidate;
            score = next;
        }

        (bool Survives, int Worth) Score(BlockPlan candidate)
        {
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

    internal static HashSet<Permanent>? Departures(Player? player, IReadOnlyList<Permanent> attackers, BlockPlan plan)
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
                    var permanent = operand switch
                    {
                        Affected.ThisObject => source,
                        Affected.TriggeringPermanent => named,
                        Affected.AttachedHost => source.AttachedTo as Permanent,
                        _ => null,
                    };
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
