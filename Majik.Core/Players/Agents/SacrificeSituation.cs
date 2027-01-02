using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// What the game in progress makes of a permanent the bot could sacrifice: whether it is leaving anyway, and
/// what it is still doing in combat (<see cref="SacrificeTradePolicy.CostOfGivingUp"/>). Read from the stack
/// (CR 405) and the combat (CR 506), which both players see.
/// </summary>
public static class SacrificeSituation
{
    private static readonly Regex Removal = Rx(@"\b(?<how>destroy|exile)s?\s+(?:up to \w+ )?(?:another )?target\s+(?<what>[^.]*)|\breturns?\s+target\s+(?<what>[^.]*)\bhand\b");
    // Only a sweeper that says no more than the kinds it takes: a condition ("with power 4 or greater",
    // "nonblack") is not read, so it dooms nothing.
    private static readonly Regex Sweeper = Rx(@"\b(?<how>destroy|exile)\s+all\s+(?<what>(?:nonland permanents|permanents|(?:(?:artifacts|creatures|enchantments|lands|planeswalkers)(?:,\s*(?:and\s+)?|\s+and\s+)?)+))(?:\s+your opponents control)?\s*(?:\.|$)");
    private static readonly Regex Damage = Rx(@"\bdeals?\s+(\d+)\s+damage\s+to\s+(?:any\s+(?:other\s+)?target|(?:up to one\s+)?target)\b");
    private static readonly Regex Modal = Rx(@"\bchoose\s+(?:one|two|three|up to|any number)\b");

    /// <summary>What is taking a permanent away.</summary>
    [Flags]
    internal enum Leaving
    {
        No = 0,
        TargetedDestruction = 1,
        TargetedRemoval = 2,
        SweptToTheGraveyard = 4,
        SweptIntoExile = 8,
        CombatDeath = 16,
        /// <summary>Control of it ends this turn, and it has done its attacking.</summary>
        GoesBack = 32,
        /// <summary>A delayed ability takes this token at the end of the combat or turn, and it has done its fighting.</summary>
        BriefToken = 64,
    }

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="permanent"/> will leave its controller if nobody answers: an
    /// opponent's object on the stack destroys, exiles, bounces, shrinks or deals lethal damage to it, it dies in this
    /// combat for nothing, it was borrowed for the turn and has attacked, or it is a token made for this combat or turn that
    /// has done its fighting. Whatever is not read (a condition, a
    /// choice of modes) dooms nothing.</summary>
    public static bool IsDoomed(Permanent permanent) => WhatTakes(permanent) != Leaving.No || HostLeaves(permanent);

    // An Aura is put into its owner's graveyard once what it enchants is gone (CR 704.5m). A host that only goes back to
    // another player stays in play.
    private static bool HostLeaves(Permanent permanent) =>
        permanent.AttachedTo is Permanent host && CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Aura)
        && (WhatTakes(host) & ~Leaving.GoesBack) != Leaving.No;

    /// <summary>Whether <paramref name="keyword"/>, gained now, keeps a doomed <paramref name="permanent"/>.</summary>
    internal static bool SavedBy(Permanent permanent, string keyword)
    {
        var taking = WhatTakes(permanent);
        return taking != Leaving.No && keyword.ToLowerInvariant() switch
        {
            "indestructible" => (taking & (Leaving.TargetedRemoval | Leaving.SweptIntoExile | Leaving.GoesBack | Leaving.BriefToken)) == 0,
            // CR 608.2b — the target is illegal when it would resolve.
            "hexproof" or "shroud" => (taking & ~(Leaving.TargetedDestruction | Leaving.TargetedRemoval)) == 0,
            _ => false,
        };
    }

    internal static bool IsAboutToBeStolen(Permanent permanent, Players.Player controller)
    {
        if (controller.Game?.Services.Stack is not { IsEmpty: false } stack) return false;
        foreach (var entry in stack.GetAll())
        {
            if (ReferenceEquals(entry.Controller, controller)) continue;
            var (text, targets) = TextAndTargets(entry);
            if (!Modal.IsMatch(text) && text.Contains("gain control of target", StringComparison.OrdinalIgnoreCase)
                && targets.Any(target => ReferenceEquals(target, permanent))) return true;
        }
        return false;
    }

    // CR 117.3b, 608.1. Defer the choice to give up an Aura or its host until our prevention resolves.
    internal static bool LostBeforePrevention(Permanent permanent, Player self) =>
        WhatTakes(permanent, self) != Leaving.No;

    private static Leaving WhatTakes(Permanent permanent, Player? waiting = null)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if ((permanent.Controller ?? permanent.Owner) is not { Game: { } game } controller) return Leaving.No;
        var taking = Leaving.No;
        if (!game.Services.Stack.IsEmpty)
            foreach (var entry in game.Services.Stack.ObjectsTopFirst)
            {
                if (waiting is not null && TurnDamageWorth.OwnPrevention(entry, waiting)) return taking;
                if (entry is DelayedTriggeredAbility delayed && BriefTokenPolicy.Takes(delayed, permanent))
                    taking |= Leaving.BriefToken;
                if (!ReferenceEquals(entry.Controller, controller)) taking |= TakenBy(entry, permanent);
            }
        if (BriefTokenPolicy.HasServed(permanent)) taking |= Leaving.BriefToken;
        if (DiesInCombatForNothing(permanent, game.Combat)) taking |= Leaving.CombatDeath;
        if (permanent.IsTapped && !ReferenceEquals(permanent.Owner, controller)
            && game.Combat is not { CombatDamageDealt: false }
            && game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>().Any(e =>
                e.Control is not null && e.ExpiresAtEndOfTurn && ReferenceEquals(e.SimAnchorPermanent, permanent)))
            taking |= Leaving.GoesBack;
        return taking;
    }

    private static Leaving TakenBy(object entry, Permanent permanent)
    {
        var (text, targets) = TextAndTargets(entry);
        if (text.Length == 0 || Modal.IsMatch(text)) return Leaving.No;
        var indestructible = CombatAbilities.HasIndestructible(permanent);
        bool Takes(Match match, out bool destroys)
        {
            destroys = match.Groups["how"].Value.Equals("destroy", StringComparison.OrdinalIgnoreCase);
            return !(destroys && ShieldCounter.SurvivesDestroy(permanent)) && SacrificeGain.IsOfKind(permanent, match.Groups["what"].Value);
        }

        if (Sweeper.Match(text) is { Success: true } sweeper && Takes(sweeper, out var sweeps))
            return sweeps ? Leaving.SweptToTheGraveyard : Leaving.SweptIntoExile;
        if (!targets.Any(t => ReferenceEquals(t, permanent))) return Leaving.No;
        if (Removal.Match(text) is { Success: true } removal && Takes(removal, out var kills))
            return kills ? Leaving.TargetedDestruction : Leaving.TargetedRemoval;
        // CR 704.5f: no toughness left, which indestructible does not stop.
        var shrink = SacrificeGain.MinusCounter.IsMatch(text) ? 1
            : SacrificeGain.TargetShrink.Match(text) is { Success: true } less ? SacrificeGain.Count(less.Groups["t"].Value) : 0;
        if (shrink > 0 && SacrificeGain.ShrinksToDeath(permanent, shrink)) return Leaving.TargetedRemoval;
        return !indestructible && permanent.IsEffectivelyCreature() && Damage.Match(text) is { Success: true } damage
            && DamageFrom(entry, permanent, int.Parse(damage.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                >= permanent.GetEffectiveToughness() - permanent.MarkedDamage
            ? Leaving.TargetedDestruction
            : Leaving.No;
    }

    // It dies, and neither it nor those fighting beside it kill anything it fights; a blocker that holds back a
    // trampler still does something (CR 702.19b).
    private static bool DiesInCombatForNothing(Permanent permanent, CombatState? state)
    {
        if (state is not { BlockersDeclared: true, CombatDamageDealt: false } combat
            || !permanent.IsEffectivelyCreature() || permanent.HasRegenerationShield || CombatAbilities.HasIndestructible(permanent)) return false;
        var opposing = Fighting(combat, permanent);
        if (opposing.Count == 0) return false;
        return DiesOf(CombatHits(permanent, opposing), permanent)
            && !(combat.IsBlocking(permanent) && opposing.Any(CombatAbilities.HasTrample))
            && !opposing.Any(c => DiesOf(CombatHits(c, Fighting(combat, c)), c));
    }

    internal static bool DiesOf((int Amount, bool Deadly) hits, Permanent creature) =>
        hits.Deadly || hits.Amount >= creature.GetEffectiveToughness() - creature.MarkedDamage;

    /// <summary>What <paramref name="dealers"/> deal to <paramref name="victim"/> in this combat once every shield and
    /// replacement on the table has applied, one strike step after the other (CR 510.2, 615.1, 616.1), and whether damage from a
    /// source with deathtouch is among it.</summary>
    internal static (int Amount, bool Deadly) CombatHits(Permanent victim, IReadOnlyList<Permanent> dealers)
    {
        var preview = victim.Controller?.Game?.Services.Replacements.PreviewProposedDamageSequence(greatest: false);
        var (total, deadly) = (0, false);
        var combat = victim.Controller?.Game?.Combat;
        var early = combat?.DamageStep is CombatState.DamageProgress.Starting or CombatState.DamageProgress.FirstStrike;
        if (early)
            foreach (var dealer in dealers)
                if (CombatAbilities.HasFirstOrDoubleStrike(dealer)) Add(dealer, strikeStep: 1);

        foreach (var dealer in dealers)
        {
            if (!CombatAbilities.HasDoubleStrike(dealer)
                && (combat?.FirstStrikers?.Contains(dealer.Ref) ?? CombatAbilities.HasFirstOrDoubleStrike(dealer))) continue;
            // CR 510.4. In a duel, lethal first-strike damage removes the opposing creature before it can hit back.
            if (early && dealers.Count == 1 && CombatAbilities.HasFirstOrDoubleStrike(victim)
                && !CombatAbilities.HasIndestructible(dealer) && Fighting(combat!, dealer).Count == 1
                && FirstStrikeRemoves(dealer)) continue;
            Add(dealer, strikeStep: 2);
        }
        return (total, deadly);

        void Add(Permanent dealer, int strikeStep)
        {
            var amount = dealer.CombatDamagePower();
            if (amount > 0 && preview is not null && DamageFunnel.IntentFor(victim, amount, dealer, combat: true) is { } hit)
                amount = preview(hit, null, strikeStep) is { } result && result.Target == victim ? result.Amount : 0;
            if (amount <= 0) return;
            total += amount;
            deadly |= CombatAbilities.HasDeathtouch(dealer);
        }

        bool FirstStrikeRemoves(Permanent dealer)
        {
            var amount = StandingDamageForecast.Arriving(victim.Controller?.Replacements, dealer,
                victim.CombatDamagePower(), victim, combat: true);
            return amount > 0 && DiesOf((amount, CombatAbilities.HasDeathtouch(victim)), dealer);
        }
    }

    /// <summary>How much of <paramref name="amount"/> the object on the stack deals to <paramref name="permanent"/> once
    /// every shield and replacement on the table has applied (CR 615.1, 616.1).</summary>
    internal static int DamageFrom(object entry, Permanent permanent, int amount)
    {
        if (DamageSourceScope.SourceOf(entry) is not { } source) return amount;
        using var resolving = DamageSourceScope.Enter(entry);
        return StandingDamageForecast.Arriving(permanent.Controller?.Game?.Services.Replacements, permanent, amount, source);
    }

    /// <summary>Whether giving up <paramref name="given"/> lets an opponent's creatures kill
    /// <paramref name="self"/> with their next attack where the blockers left would have stopped it: each untapped
    /// creature stops the biggest attacker that is left (CR 509.1). Only what everyone sees is counted.</summary>
    internal static bool OpensALethalAttack(Player self, IReadOnlyList<Player> players, IReadOnlyCollection<Permanent> given)
    {
        bool Blocks(Permanent p) => p.IsEffectivelyCreature() && !p.IsTapped;
        var lost = given.Count(p => Blocks(p) && !IsDoomed(p));
        if (lost == 0) return false;
        var blockers = self.Zones.Battlefield.GetCards().OfType<Permanent>().Count(Blocks);
        return AttacksOn(self, players).Any(kills => !kills(blockers, 0) && kills(blockers - lost, 0));
    }

    /// <summary>Whether paying <paramref name="life"/> brings <paramref name="self"/> within reach of an opponent's next
    /// attack that the life kept would have survived (CR 119.4), counted as <see cref="OpensALethalAttack"/> counts it.
    /// <paramref name="answered"/> attackers are dealt with by what the life pays for.</summary>
    internal static bool LifeOpensALethalAttack(Player self, IReadOnlyList<Player> players, int life, int answered)
    {
        var stopped = answered + self.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsEffectivelyCreature() && !p.IsTapped);
        return AttacksOn(self, players).Any(kills => !kills(stopped, 0) && kills(stopped, life));
    }

    /// <summary>Whether an opponent's next attack kills <paramref name="self"/> as the board stands, counted as
    /// <see cref="OpensALethalAttack"/> counts it.</summary>
    internal static bool FacesALethalAttack(Player self, IReadOnlyList<Player> players)
    {
        var stopped = self.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsEffectivelyCreature() && !p.IsTapped);
        return AttacksOn(self, players).Any(kills => kills(stopped, 0));
    }

    // For each opponent: does its attack kill once the biggest attackers are stopped and that much life is gone already?
    private static IEnumerable<Func<int, int, bool>> AttacksOn(Player self, IReadOnlyList<Player> players)
    {
        foreach (var opponent in players)
        {
            if (ReferenceEquals(opponent, self) || opponent.HasLost) continue;
            var attackers = opponent.Zones.Battlefield.GetCards().OfType<Permanent>()
                .Where(c => c.IsEffectivelyCreature() && !BlockLegality.DefenderStopsAttack(c))
                .Select(c => OpponentThreat.HarmOf(c, OpponentThreat.AttackDamage(c)))
                .OrderByDescending(h => h.Life + h.Poison)
                .ToList();
            yield return (stopped, life) => attackers.Skip(stopped)
                .Aggregate(new OpponentThreat.Harm(life, 0), (sum, harm) => sum + harm).Kills(self);
        }
    }

    // CR 509.1. A newly fetched blocker needs a legal block of its own. A removed attacker contributes no damage.
    internal static bool FacesALethalAttack(Player self, IReadOnlyList<Player> players, Permanent? withoutAttacker,
        Permanent? extraBlocker)
    {
        var blockers = self.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => p.IsEffectivelyCreature() && !p.IsTapped).ToList();
        if (extraBlocker is not null) blockers.Add(extraBlocker);
        var available = new List<Permanent>(blockers.Count);
        var assigned = new List<Permanent>(blockers.Count);
        foreach (var opponent in players)
        {
            if (!CardData.ContextOpponents.AreOpposed(self, opponent) || opponent.HasLost) continue;
            available.Clear();
            available.AddRange(blockers);
            var attackers = opponent.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(c => !ReferenceEquals(c, withoutAttacker) && c.IsEffectivelyCreature() && !BlockLegality.DefenderStopsAttack(c))
                .Select(attacker => (Attacker: attacker, Harm: OpponentThreat.HarmOf(attacker, OpponentThreat.AttackDamage(attacker))))
                .OrderByDescending(attack => attack.Harm.Life + attack.Harm.Poison);
            var harm = new OpponentThreat.Harm(0, 0);
            foreach (var (attacker, hit) in attackers)
            {
                if (!CombatAbilities.HasTrample(attacker))
                {
                    var needed = CombatDeclarationRules.MinBlockers(attacker);
                    assigned.Clear();
                    foreach (var blocker in available)
                    {
                        if (!BlockLegality.CanBlock(blocker, attacker, self.Game?.Services.Effects)) continue;
                        assigned.Add(blocker);
                        if (assigned.Count == needed) break;
                    }
                    if (assigned.Count == needed)
                    {
                        foreach (var blocker in assigned) available.Remove(blocker);
                        continue;
                    }
                }
                harm += hit;
            }
            if (harm.Kills(self)) return true;
        }
        return false;
    }

    /// <summary>What <paramref name="permanent"/> would still do in this combat, in
    /// <see cref="SacrificeTradePolicy.Value"/> points: an unblocked attacker's damage, the creature it is
    /// killing, the damage its block stops.</summary>
    public static int CombatWorth(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if ((permanent.Controller ?? permanent.Owner) is not { Game.Combat: { CombatDamageDealt: false } combat })
            return 0;
        var power = Math.Max(0, permanent.GetEffectivePower());
        if (combat.IsAttacking(permanent))
        {
            var blockers = Fighting(combat, permanent);
            if (blockers.Count == 0) return combat.IsBlocked(permanent) ? 0 : power + 1;
            return blockers.Where(b => b.GetEffectiveToughness() - b.MarkedDamage <= power)
                .Select(b => SacrificeTradePolicy.Value(b)).DefaultIfEmpty(1).Max();
        }
        if (!combat.IsBlocking(permanent)) return 0;
        return Fighting(combat, permanent).Sum(a => Math.Max(0, a.GetEffectivePower())) + 1;
    }

    /// <summary>The creatures <paramref name="creature"/> is blocking or blocked by.</summary>
    internal static IReadOnlyList<Permanent> Fighting(CombatState combat, Permanent creature) =>
        combat.IsAttacking(creature) ? combat.BlockersOf(creature)
        : combat.IsBlocking(creature) ? combat.AttackersBlockedBy(creature)
        : Array.Empty<Permanent>();

    // A spell does what its card says. A permanent can print other abilities, or have one that another card gave it, so an
    // ability is read by its own effects, then by its own words, else by the one line of the card that targets.
    private static (string Text, IEnumerable<object> Targets) TextAndTargets(object entry) => entry switch
    {
        Majik.Core.Spells.Spell spell => (OracleOf(spell.Card), spell.ChosenTargets),
        ActivatedAbility { Label: { } words } ability when words.Contains("target", StringComparison.OrdinalIgnoreCase) =>
            (TextOf(null, ability.Effects) is var own && Takes(own) ? own : words, Objects(ability.Targets)),
        ActivatedAbility ability => (TextOf(ability.Source, ability.Effects), Objects(ability.Targets)),
        TriggeredAbility ability => (TextOf(ability.Source, ability.Effects), Objects(ability.Targets)),
        _ => ("", Array.Empty<object>()),
    };

    private static bool Takes(string text) => Removal.IsMatch(text) || Damage.IsMatch(text) || Sweeper.IsMatch(text)
        || SacrificeGain.MinusCounter.IsMatch(text) || SacrificeGain.TargetShrink.IsMatch(text);

    private static string TextOf(object? source, IReadOnlyList<IEffect> effects)
    {
        var own = string.Join(" ", effects.Select(e => e.Description + "."));
        if (source is not ICard card || Takes(own)) return own;
        var targeting = OracleOf(card).Split('\n')
            .Where(line => line.Contains("target", StringComparison.OrdinalIgnoreCase)).ToList();
        return targeting.Count == 1 ? targeting[0] : own;
    }

    private static IEnumerable<object> Objects(IReadOnlyList<ITarget> targets) =>
        targets.Select(t => t is Target { TargetObject: { } chosen } ? chosen : (object)t);

    /// <summary>The printed text of <paramref name="card"/>, without reminder text; empty for a token or a card
    /// the pool does not hold.</summary>
    internal static string OracleOf(ICard card) => string.IsNullOrEmpty(card.Name)
        ? ""
        : Reminder.Replace(CardData.EmbeddedCardRepository.Shared.GetByName(card.Name)?.OracleText ?? "", "");

    private static readonly Regex Reminder = Rx(@"\s*\([^)]*\)");
}
