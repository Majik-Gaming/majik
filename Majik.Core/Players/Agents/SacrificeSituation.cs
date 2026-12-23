using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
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
    private static readonly Regex Removal = Rx(@"\b(destroys?|exiles?)\s+(up to \w+ )?(another )?target\b|\breturns?\s+target\b[^.]*\bhand\b");
    private static readonly Regex Sweeper = Rx(@"\b(destroy|exile)\s+all\s+(\w+\s+)?(creatures|permanents|nonland permanents)\b");
    private static readonly Regex Damage = Rx(@"\bdeals?\s+(\d+)\s+damage\b");

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="permanent"/> will leave its controller however they answer: an
    /// opponent's object on the stack destroys, exiles, bounces or deals lethal damage to it, or it dies in this
    /// combat without taking anything with it.</summary>
    public static bool IsDoomed(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if ((permanent.Controller ?? permanent.Owner) is not { Game: { } game } controller) return false;
        var creature = permanent.IsEffectivelyCreature();
        var left = creature ? permanent.GetEffectiveToughness() - permanent.MarkedDamage : 0;
        var indestructible = CombatAbilities.HasKeyword(permanent, "Indestructible");

        if (!game.Services.Stack.IsEmpty)
        {
            foreach (var entry in game.Services.Stack.GetAll())
            {
                if (ReferenceEquals(entry.Controller, controller)) continue;
                var (source, targets) = SourceAndTargets(entry);
                if (source is null) continue;
                var text = OracleOf(source);
                if (creature && !indestructible && Sweeper.IsMatch(text)) return true;
                if (!targets.Any(t => ReferenceEquals(t, permanent))) continue;
                if (Removal.Match(text) is { Success: true } removal
                    && !(indestructible && removal.Value.StartsWith("destroy", StringComparison.OrdinalIgnoreCase)))
                    return true;
                if (creature && !indestructible && Damage.Match(text) is { Success: true } damage
                    && int.Parse(damage.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= left)
                    return true;
            }
        }

        if (!creature || indestructible) return false;
        if (game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat) return false;
        var opposing = Fighting(combat, permanent);
        if (opposing.Count == 0) return false;
        var power = permanent.GetEffectivePower();
        return opposing.Sum(c => Math.Max(0, c.GetEffectivePower())) >= left
            && opposing.All(c => c.GetEffectiveToughness() - c.MarkedDamage > power);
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

    private static (ICard? Source, IEnumerable<object> Targets) SourceAndTargets(object entry) => entry switch
    {
        Majik.Core.Spells.Spell spell => (spell.Card, spell.ChosenTargets),
        IActivatedAbility ability => (ability.Source as ICard, Objects(ability.Targets)),
        ITriggeredAbility ability => (ability.Source as ICard, Objects(ability.Targets)),
        _ => (null, Array.Empty<object>()),
    };

    private static IEnumerable<object> Objects(IReadOnlyList<ITarget> targets) =>
        targets.Select(t => t is Target { TargetObject: { } chosen } ? chosen : (object)t);

    /// <summary>The printed text of <paramref name="card"/>, without reminder text; empty for a token or a card
    /// the pool does not hold.</summary>
    internal static string OracleOf(ICard card) => string.IsNullOrEmpty(card.Name)
        ? ""
        : Reminder.Replace(CardData.EmbeddedCardRepository.Shared.GetByName(card.Name)?.OracleText ?? "", "");

    private static readonly Regex Reminder = Rx(@"\s*\([^)]*\)");
}
