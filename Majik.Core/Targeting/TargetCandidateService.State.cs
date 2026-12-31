using System;
using System.Collections.Generic;
using System.Linq;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.Targeting;

public static partial class TargetCandidateService
{
    private static readonly System.Text.RegularExpressions.Regex DifferentManaValues = new(
        @"\b(?:with|each\s+(?:have|has|with)\s+a)\s+different\s+mana\s+values?\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// #4369 — CR 115.1: the riders of a target's own words that name its
    /// status or a grouping word rather than a colour or type: "tapped" /
    /// "untapped" (CR 110.5), "attacking" / "blocking" (CR 506.4), "face-down"
    /// (CR 708.2), "historic" (artifact, legendary or Saga, CR 700.6), "outlaw"
    /// / "non-outlaw" (Assassin, Mercenary, Pirate, Rogue or Warlock)
    /// and "with a kicker ability" (CR 702.33). A permanent's status and
    /// subtypes are its current ones (CR 613).
    /// </summary>
    private static bool MeetsStateRiders(object o, ICard c, string? description)
    {
        var phrase = TargetNounPhrase(description);
        var words = Word.Matches(phrase).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        var p = o as Permanent;

        if (p is not null)
        {
            if (words.Contains("snow") && !p.GetEffectiveSupertypes().Contains(CardSupertype.Snow)) return false;
            if (words.Contains("noncommander") && p.Owner?.Game?.Commanders.IsCommander(p) == true) return false;
            if (words.Contains("modified") && !CurrentCharacteristics.IsModified(p)) return false;
            if (description?.Contains("with another Aura attached to it", StringComparison.OrdinalIgnoreCase) == true
                && !p.Attachments.Any(a => CurrentCharacteristics.HasSubtype(a, CardSubtype.Aura))) return false;
            if (words.Contains("tapped") && !p.IsTapped) return false;
            if (words.Contains("untapped") && p.IsTapped) return false;
            if (words.Contains("face-down") && !p.IsFaceDown) return false;
            var attacking = words.Contains("attacking");
            var blocking = words.Contains("blocking");
            if (attacking || blocking)
            {
                var combat = Majik.Core.Combat.CombatStatus.Of(p);
                var inCombat = combat is not null
                    && ((attacking && combat.IsAttacking(p)) || (blocking && combat.IsBlocking(p)));
                if (!inCombat) return false;
            }
        }

        if (words.Contains("historic") && !HistoricCharacteristics.Matches(c))
            return false;
        if (words.Contains("outlaw") && !SubtypeClasses.Outlaws.Any(st => CurrentCharacteristics.HasSubtype(c, st))) return false;
        if ((words.Contains("non-outlaw") || words.Contains("nonoutlaw"))
            && SubtypeClasses.Outlaws.Any(st => CurrentCharacteristics.HasSubtype(c, st)))
            return false;

        var d = (description ?? string.Empty).ToLowerInvariant();
        if (d.Contains("with a kicker ability") && !Majik.Core.CardData.KickerAbilityDetector.HasKickerAbility(c))
            return false;
        return true;
    }

    /// <summary>CR 115.9a. A single target means one announced position,
    /// including a target that is now illegal. Each target word counts.</summary>
    private static bool MeetsSingleTargetRider(object o, string? description) =>
        !(description ?? string.Empty).Contains("with a single target", StringComparison.OrdinalIgnoreCase)
        || Majik.Core.Stack.StackEntry.Unwrap(o) switch
        {
            Majik.Core.Spells.Spell spell => spell.ChosenTargets.Count == 1,
            Majik.Core.Abilities.ActivatedAbility activation => activation.ChosenTargets.Sum(slot => slot.Count) == 1,
            Majik.Core.Abilities.TriggeredAbility trigger => trigger.ChosenTargets.Sum(slot => slot.Count) == 1,
            _ => false,
        };

    /// <summary>
    /// #4369 — CR 601.2c: <paramref name="picks"/> with the repeats a rider on
    /// the chosen targets together forbids removed, keeping the first of each:
    /// "any number of target creature cards ... with different mana value"
    /// (Agadeem's Awakening) takes at most one card of each mana value.
    /// Returns <paramref name="picks"/> itself when nothing is removed.
    /// </summary>
    public static IReadOnlyList<object> WithoutSetRiderRepeats(IReadOnlyList<object> picks, string? description)
    {
        ArgumentNullException.ThrowIfNull(picks);
        if (!RequiresDifferentManaValues(description)) return picks;
        var seen = new HashSet<int>();
        var kept = picks.Where(o => TargetManaValue(o) is not int mv || seen.Add(mv)).ToList();
        return kept.Count == picks.Count ? picks : kept;
    }

    // CR 601.2c: the first picked card fixes the owner. Group the pool only when determining feasibility.
    internal static IReadOnlyList<object> FromFirstGraveyard(IReadOnlyList<object> picks)
    {
        if (picks.Count < 2 || picks[0] is not ICard first) return picks;
        List<object>? kept = null;
        for (var i = 1; i < picks.Count; i++)
        {
            if (picks[i] is ICard card && ReferenceEquals(card.Owner, first.Owner))
            {
                kept?.Add(card);
                continue;
            }
            kept ??= picks.Take(i).ToList();
        }
        return kept ?? picks;
    }

    internal static IEnumerable<IGrouping<Player?, ICard>> ByGraveyard(IReadOnlyList<object> pool) =>
        pool.OfType<ICard>().GroupBy(card => card.Owner);

    internal static int LargestGraveyard(IReadOnlyList<object> pool) =>
        ByGraveyard(pool).Select(group => group.Count()).DefaultIfEmpty().Max();

    internal static bool RequiresDifferentManaValues(string? description) =>
        DifferentManaValues.IsMatch(description ?? string.Empty);

    internal static int? TargetManaValue(object target) => target switch
    {
        Majik.Core.Spells.ISpell spell => Majik.Core.Rules.SpellManaValue.Of(spell),
        _ => CardOf(target) is { } card ? CurrentCharacteristics.ManaValue(card) : null,
    };
}
