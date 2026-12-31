using System.Collections.Frozen;
using Majik.Core.Cards;
using Majik.Core.Combat;

namespace Majik.Core.Abilities;

/// <summary>
/// What a <see cref="KeywordAbility"/> marker stands for. Since #3839 every
/// card carries a marker for each keyword it prints (CR 702), bound from the
/// card data. A marker does not claim behaviour on its own: a keyword works
/// only when an engine reader enforces it from the marker
/// (<see cref="IsReadFromMarker"/>), or something builds its ability (a
/// factory, or the binder's own triggered ability for prowess, undying and
/// evoke). A marker that is neither is a label.
/// <para>
/// A reader can use <see cref="HasFactoryMarker"/> to distinguish a typed marker from a label
/// the binder added from the card data.
/// </para>
/// </summary>
public static class KeywordMarkers
{
    internal const string Uncounterable = "Uncounterable";
    internal const string Uncopiable = "Uncopiable";

    internal static bool IsUncopiable(KeywordAbility marker) =>
        string.Equals(marker.Keyword, Uncopiable, StringComparison.OrdinalIgnoreCase);

    internal static bool IsUncounterable(KeywordAbility marker) =>
        string.Equals(marker.Keyword, Uncounterable, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Keywords an engine reader enforces from the marker alone, for any card:
    /// combat (CR 702.2-702.19, 702.28-702.31, 702.36, 702.13, 702.14,
    /// 702.118, 702.90, 702.164), targeting (CR 702.11, 702.18), timing
    /// (CR 702.8), cost payment (CR 702.51 convoke, 702.66 delve, 702.126
    /// improvise) and the "has a kicker ability" query (CR 702.33).
    /// </summary>
    private static readonly HashSet<string> ReadFromMarker = new(StringComparer.OrdinalIgnoreCase)
    {
        "Flying", "Reach", "Trample", "Deathtouch", "Vigilance", "Haste", "Lifelink",
        "Indestructible", "Menace", "Defender", "First strike", "Double strike", "Flanking",
        "Shadow", "Horsemanship", "Fear", "Intimidate", "Skulk",
        "Plainswalk", "Islandwalk", "Swampwalk", "Mountainwalk", "Forestwalk", "Desertwalk",
        "Wither", "Infect", "Toxic", Effects.UnleashReplacement.Keyword, Effects.RiotReplacement.Keyword,
        Keywords.AscendRules.Keyword, Keywords.SpeedRules.Start,
        "Hexproof", "Shroud", "Flash",
        "Convoke", "Delve", "Improvise", "Assist",
        "Kicker", "Multikicker",
    };

    /// <summary>
    /// Keywords a reader reads with their number off each marker, so every instance is its own ability and equal
    /// numbers add up like different ones (CR 702.164b). A numbered keyword that is a triggered ability is not one
    /// of these (<see cref="KeywordTriggers"/>). A new one is added here: the binder, a definition, a grant and the
    /// definition writer read this list.
    /// </summary>
    private static readonly FrozenSet<string> Numbered = new[] { "Toxic" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>True for a numbered keyword that works from its markers.</summary>
    internal static bool IsNumbered(string keyword) => Numbered.Contains(keyword);

    /// <summary>True when an engine reader enforces <paramref name="keyword"/>
    /// from its marker on any card. "Hexproof from [quality]" counts
    /// (CR 702.11d-e).</summary>
    public static bool IsReadFromMarker(string keyword) =>
        ReadFromMarker.Contains(keyword)
        || IsIntrinsicCombatMarker(keyword)
        || string.Equals(keyword, Uncounterable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, Uncopiable, StringComparison.OrdinalIgnoreCase)
        || keyword.StartsWith("Hexproof from ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Intrinsic combat restrictions and requirements represented by a marker.</summary>
    internal static bool IsIntrinsicCombatMarker(string keyword) =>
        string.Equals(keyword, CombatAbilities.AttacksEachCombat, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatAbilities.Unblockable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatAbilities.CantBlock, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatAbilities.CanBlockOnlyFlying, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatAbilities.AllAbleBlockers, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatDeclarationRules.CantAttackAloneKeyword, StringComparison.OrdinalIgnoreCase)
        || string.Equals(keyword, CombatDeclarationRules.CantBlockAloneKeyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>The keywords the binder builds a triggered ability for.</summary>
    public static bool IsBuiltByBinder(string keyword) =>
        KeywordTriggers.Has(keyword) || string.Equals(keyword, Keywords.EvokeFactory.Keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>The keywords that work from their marker on any card.</summary>
    public static IReadOnlyCollection<string> ReadFromMarkerKeywords => ReadFromMarker;

    /// <summary>
    /// True when <paramref name="marker"/> on <paramref name="card"/> is only a
    /// label: the binder added it from the card data, no reader enforces the
    /// keyword from a marker, the card was not built with what it defines, and the card has no triggered ability built for
    /// that keyword. A factory's own marker is never a label: the factory
    /// that typed it is taken to wire the keyword.
    /// </summary>
    public static bool IsLabelOnly(ICard card, KeywordAbility marker)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(marker);
        if (!marker.FromCardData) return false;
        if (IsReadFromMarker(marker.Keyword)) return false;
        // CR 604.3, 702.73a: changeling is the card's characteristic as it is built, not a label.
        if (string.Equals(marker.Keyword, Changeling.Keyword, StringComparison.OrdinalIgnoreCase) && Changeling.IsEveryCreatureType(card)) return false;
        return !card.Abilities.Any(a => IsBuiltFor(a, marker.Keyword));
    }

    /// <summary>
    /// True when <paramref name="ability"/> is the built ability of
    /// <paramref name="keyword"/>: a triggered ability tagged with it
    /// (prowess, undying, evoke, storm, mobilize), or another ability object
    /// that names itself after it ("Affinity for artifacts").
    /// </summary>
    private static bool IsBuiltFor(object ability, string keyword) => ability switch
    {
        KeywordAbility => false,
        TriggeredAbility t => string.Equals(t.KeywordName, keyword, StringComparison.OrdinalIgnoreCase),
        IStaticAbility s => NamesItself(s.Description, keyword),
        Majik.Core.Costs.CostModifierAbility c => string.Equals(c.KeywordName, keyword, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private static bool NamesItself(string? description, string keyword) =>
        description is { } d && d.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
        && (d.Length == keyword.Length || !char.IsLetter(d[keyword.Length]));

    /// <summary>
    /// True when <paramref name="card"/> carries a <paramref name="keyword"/>
    /// marker installed by a definition, grant or factory (not one bound from the card data).
    /// </summary>
    public static bool HasFactoryMarker(ICard card, string keyword)
    {
        ArgumentNullException.ThrowIfNull(card);
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is KeywordAbility { FromCardData: false } marker
                && string.Equals(marker.Keyword, keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
