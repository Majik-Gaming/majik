using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData;

/// <summary>
/// Builds an Aura's single target request (CR 303.4a, 601.2c).
/// The resulting spell enters the battlefield attached to that target
/// through the zone service (CR 608.3c).
/// </summary>
public static class AuraSpellDefinitionBuilder
{
    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for an Aura.
    /// </summary>
    /// <param name="aura">The Aura permanent being cast.</param>
    /// <param name="targetDescription">Human-readable description for
    /// the target request (e.g. "target land").</param>
    /// <param name="legalCandidates">Candidates (Permanent instances) the
    /// agent will choose from. Typically all current-battlefield
    /// permanents that match the aura's enchanted-noun predicate.</param>
    /// <param name="intent">Optional bot-intent label.</param>
    public static SpellDefinition ForAura(
        Permanent aura,
        string targetDescription,
        IReadOnlyList<object> legalCandidates,
        BotIntent intent = BotIntent.None)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(targetDescription);
        ArgumentNullException.ThrowIfNull(legalCandidates);

        var request = TargetRequest.For(
                legalCandidates.Count > 0
                    ? TargetSpec.Among(targetDescription, legalCandidates)
                    : TargetSpec.Target(targetDescription),
                intent);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[] { request },
            EffectFactory: static _ => Array.Empty<IEffect>());
    }

    /// <summary>
    /// Convenience overload: filter <paramref name="battlefield"/> by
    /// <paramref name="predicate"/> to produce the candidate list, then
    /// build the Aura spell definition.
    /// </summary>
    public static SpellDefinition ForAura(
        Permanent aura,
        string targetDescription,
        IEnumerable<Permanent> battlefield,
        Func<Permanent, bool> predicate,
        BotIntent intent = BotIntent.None)
    {
        ArgumentNullException.ThrowIfNull(battlefield);
        ArgumentNullException.ThrowIfNull(predicate);

        var candidates = battlefield
            .Where(predicate)
            .Cast<object>()
            .ToList();
        return ForAura(aura, targetDescription, candidates, intent);
    }

    /// <summary>
    /// Oracle-text overload: parse the "Enchant X" clause out of
    /// <paramref name="oracleText"/> via <see cref="AuraEnchantClauseParser"/>
    /// and use that as the legality predicate.
    ///
    /// CR 702.5b — the printed "Enchant X" line is the canonical source for
    /// an Aura's target type. Use this overload when a card factory just
    /// wants to defer to the printed oracle rather than re-encoding the
    /// predicate.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the parser
    /// can't recognise an "Enchant X" clause in <paramref name="oracleText"/>.
    /// Callers with bespoke clauses ("Enchant nonbasic land", etc.) should
    /// use the explicit-predicate overload above.</exception>
    public static SpellDefinition ForAuraFromOracle(
        Permanent aura,
        string oracleText,
        IEnumerable<Permanent> battlefield,
        BotIntent intent = BotIntent.None)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(oracleText);
        ArgumentNullException.ThrowIfNull(battlefield);

        var predicate = AuraEnchantClauseParser.ParseTargetPredicate(oracleText)
            ?? throw new InvalidOperationException(
                $"AuraEnchantClauseParser could not derive a target " +
                $"predicate from oracle text: \"{oracleText}\". Pass an " +
                $"explicit predicate via the other ForAura overload.");

        // Derive the human-readable description from the matched noun so
        // bots/UIs see "target land" rather than "target permanent".
        var description = DescribeFromOracle(oracleText);

        return ForAura(aura, description, battlefield, predicate, intent);
    }

    private static string DescribeFromOracle(string oracleText)
    {
        // Lightweight echo of the parser's regex — surfaces the noun for
        // a friendly target description. Falls back to "target permanent"
        // if the noun can't be re-derived (shouldn't happen because the
        // caller already validated the clause).
        var match = System.Text.RegularExpressions.Regex.Match(
            oracleText,
            @"(?im)^\s*[*_]?\s*Enchant\s+(?<noun>[a-z]+)\s*[*_]?\s*(?:[.\r\n]|$)");
        if (!match.Success) return "target permanent";
        var noun = match.Groups["noun"].Value.ToLowerInvariant();
        if (noun.EndsWith('s') && noun.Length > 1) noun = noun[..^1];
        return $"target {noun}";
    }
}
