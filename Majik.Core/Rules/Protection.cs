using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;

namespace Majik.Core.Rules;

/// <summary>
/// CR 702.16 helpers — answer "does this permanent have protection from
/// X?". Quality strings on <see cref="ProtectionAbility"/> are matched
/// case-insensitively. Common buckets:
///   - colour: "white" "blue" "black" "red" "green" "all colors"
///   - type: "creatures" "artifacts" "enchantments" "lands"
///           "planeswalkers" "instants" "sorceries"
///   - name: any other free-form string
/// </summary>
public static class Protection
{
    /// <summary>
    /// A source with no characteristics: what targeting asks about when it
    /// does not know the spell or ability's source. Only "protection from
    /// everything" (CR 702.16j) matches it.
    /// </summary>
    public static readonly object UnknownSource = new();

    /// <summary>
    /// #3892 — THE protection predicate (CR 702.16). True when
    /// <paramref name="protectedObject"/> (a card or permanent, or a player)
    /// has protection from <paramref name="source"/> (a card, a spell, an
    /// ability, or the object an ability or damage comes from). Damage
    /// (702.16e, via <see cref="Effects.ProtectionDamagePrevention"/>),
    /// enchant/equip/fortify and the state-based unattach (702.16c-d,
    /// 704.5m-n), blocking (702.16f) and targeting (702.16b) all ask this.
    /// A permanent with the stated quality can't target itself with its
    /// abilities (Rule 702.16b). It is the source of its own damage (Rule 120.7),
    /// so protection prevents that damage when it can be prevented
    /// (Rules 702.16e and 615.12).
    /// Attachment legality independently forbids self-attachment for Auras
    /// and Equipment (Rules 303.4d and 301.5c).
    /// </summary>
    public static bool IsProtectedFrom(object? protectedObject, object? source) =>
        IsProtectedFrom(protectedObject, source, null);

    internal static bool IsProtectedFrom(object? protectedObject, object? source, Effects.PaymentDamageView? payment)
    {
        if (protectedObject is null || source is null) return false;
        switch (protectedObject)
        {
            case ICard card:
                // Asked for each pair of every block offer (CR 509.1b, 702.16b): an index loop, because a LINQ iterator and a
                // boxed list enumerator would allocate for each ability the creature has.
                var abilities = card.Abilities;
                for (var i = 0; i < abilities.Count; i++)
                {
                    if (Active(abilities[i]) is not { } p) continue;
                    foreach (var q in p.Qualities)
                        if (q.Matches(source)) return true;
                }
                return false;
            case Players.Player player:
                // CR 702.16 — a player's protection from a card type (Serra's Emissary).
                foreach (var type in ProtectionQuality.Characteristics.Types(source))
                    if (PlayerStaticAbilities.HasProtectionFromCardType(player, type, payment)
                        && payment?.RetainsType(source, type) != false)
                        return true;
                return false;
            default:
                return false;
        }
    }

    /// <summary>Whether the permanent has active protection, without asking about a particular damage source (CR 702.16e).</summary>
    internal static bool HasProtection(Permanent permanent)
    {
        var abilities = permanent.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (Active(abilities[i]) is not null) return true;
        return false;
    }

    private static ProtectionAbility? Active(IAbility ability) =>
        ability is ProtectionAbility { IsCurrentlyActive: true } protection ? protection : null;

    // CR 702.16. A keyword-sharing instruction asks what the permanent has, without asking about a source.
    internal static IEnumerable<(ProtectionQuality Quality, string Text)> IndividualQualities(Permanent permanent)
    {
        foreach (var ability in permanent.Abilities)
            if (Active(ability) is { } protection)
                foreach (var quality in protection.IndividualQualities())
                    yield return quality;
    }

    /// <summary>Whether protection from <paramref name="quality"/> would protect from <paramref name="source"/>
    /// (CR 702.16a); for weighing a protection not yet given.</summary>
    internal static bool QualityMatches(string quality, object source) =>
        ProtectionQuality.Parse(quality).Any(q => q.Matches(source));

    internal static bool HasProtectionFromColor(ICard card, ManaColor color)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        var name = color switch
        {
            ManaColor.White => "white",
            ManaColor.Blue => "blue",
            ManaColor.Black => "black",
            ManaColor.Red => "red",
            ManaColor.Green => "green",
            _ => "",
        };
        return Qualities(card).Any(q =>
            q == name || q == "all colors" || q == "everything");
    }

    internal static bool HasProtectionFromCardType(ICard card, CardType type)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        var plural = type switch
        {
            CardType.Creature => "creatures",
            CardType.Artifact => "artifacts",
            CardType.Enchantment => "enchantments",
            CardType.Land => "lands",
            CardType.Planeswalker => "planeswalkers",
            CardType.Instant => "instants",
            CardType.Sorcery => "sorceries",
            CardType.Kindred => "kindreds",
            CardType.Battle => "battles",
            _ => "",
        };
        return Qualities(card).Any(q => q == plural || q == "everything");
    }

    /// <summary>CR 702.16j — protection from everything: protection from each
    /// object, whatever its characteristics.</summary>
    internal static bool HasProtectionFromEverything(ICard card)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        return Qualities(card).Any(q => q == "everything");
    }

    /// <summary>
    /// CR 702.16 — protection from a creature <em>subtype</em>
    /// (Baneslayer Angel — "protection from Demons and from Dragons";
    /// CR 205.3 / CR 702.16). True if any active
    /// <see cref="ProtectionAbility"/> on <paramref name="card"/> names a
    /// subtype the <paramref name="source"/> currently has.
    ///
    /// CR 613.1d — the source's subtypes can be changed by a Layer-4
    /// type-changing effect; a <see cref="Permanent"/> source therefore reads
    /// its <em>effective</em> subtype set (so a creature animated into a Dragon
    /// is protected against, and one whose Dragon type is removed is not). A
    /// non-permanent source (an instant/sorcery with a creature subtype — rare,
    /// but legal) falls back to its printed subtypes.
    ///
    /// Quality matching is by enum name, case-insensitively, tolerant of the
    /// printed plural form ("Demons" → <see cref="CardSubtype.Demon"/>). Only
    /// protection qualities that resolve to a known <see cref="CardSubtype"/>
    /// participate — colour / card-type / name qualities are skipped here and
    /// handled by their dedicated helpers.
    /// </summary>
    internal static bool HasProtectionFromSubtype(ICard card, ICard source)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var sourceSubtypes = source is Permanent perm
            ? perm.GetEffectiveSubtypes()
            : (IReadOnlySet<CardSubtype>)CurrentCharacteristics.Subtypes(source).ToHashSet();
        if (sourceSubtypes.Count == 0) return false;

        foreach (var quality in Qualities(card))
        {
            if (TryParseSubtypeQuality(quality, out var subtype)
                && sourceSubtypes.Contains(subtype))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Maps a normalised protection-quality token to a <see cref="CardSubtype"/>.
    /// Accepts the printed plural form ("demons", "dragons", "zombies",
    /// "elves") by stripping a trailing "es"/"s"; the enum names are the
    /// canonical singular ("Demon", "Dragon"). Returns false for tokens that
    /// don't name a creature subtype (colours, card types, names).
    /// </summary>
    private static bool TryParseSubtypeQuality(string quality, out CardSubtype subtype)
    {
        subtype = default;
        if (string.IsNullOrWhiteSpace(quality)) return false;

        // Exact singular match first (Enum.TryParse is case-insensitive).
        if (Enum.TryParse(quality, ignoreCase: true, out subtype)
            && Enum.IsDefined(subtype))
        {
            return true;
        }

        // Depluralise the printed form: "dragons" -> "dragon",
        // "zombies" -> "zombie", "elves" -> not handled (no irregulars in the
        // covered set). Try "-es" then "-s".
        string singular = quality;
        if (quality.EndsWith("ies", StringComparison.Ordinal))
        {
            singular = quality[..^3] + "y"; // "faeries" -> "faery" (no enum); harmless
        }
        else if (quality.EndsWith("s", StringComparison.Ordinal))
        {
            singular = quality[..^1];
        }

        return Enum.TryParse(singular, ignoreCase: true, out subtype)
            && Enum.IsDefined(subtype);
    }


    /// <summary>
    /// Active-only qualities scan — conditional protection clauses
    /// (e.g. Etched Champion's Metalcraft rider) whose
    /// <see cref="ProtectionAbility.IsActive"/> closure currently returns
    /// false are filtered out, so the colour / type lookups behave as if
    /// the clause is not in effect. Always-on protections (IsActive
    /// null) are unaffected.
    /// </summary>
    private static IEnumerable<string> Qualities(ICard card) =>
        card.Abilities.OfType<ProtectionAbility>()
            .Where(p => p.IsCurrentlyActive)
            .Select(p => p.Quality);
}
