using System.Collections.Frozen;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>
/// The keywords that are a triggered ability built from the bearer alone, and
/// their one map to that ability (#5694). Every route that makes a keyword an
/// ability object reads it — a printed keyword (the binder, a definition), a
/// static or a timed grant, a copy — so a keyword given by any of them triggers,
/// not only marks.
/// </summary>
public static class KeywordTriggers
{
    private sealed record Entry(Func<Permanent, Player, TriggeredAbility> Build, bool OnAnyPermanent);

    private static readonly FrozenDictionary<string, Entry> ByName =
        new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase)
        {
            ["Melee"] = new(Melee.Build, OnAnyPermanent: false), // CR 702.121a
            [ProwessFactory.Keyword] = new(ProwessFactory.Build, OnAnyPermanent: false), // CR 702.108a
            // CR 702.83a — a permanent's: Cathedral of War is a land.
            ["Exalted"] = new(static (source, controller) => Exalted.Build(source, controller), OnAnyPermanent: true),
            ["Battle cry"] = new(BattleCry.Build, OnAnyPermanent: false), // CR 702.91a
            ["Ingest"] = new(Ingest.Build, OnAnyPermanent: false), // CR 702.115a
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="keyword"/> is one of these.</summary>
    public static bool Has(string keyword) => ByName.ContainsKey(keyword);

    /// <summary>True when a noncreature permanent that prints <paramref name="keyword"/> has the
    /// trigger too; the others are creature keywords.</summary>
    public static bool IsOnAnyPermanent(string keyword) => ByName.TryGetValue(keyword, out var entry) && entry.OnAnyPermanent;

    /// <summary>The triggered ability <paramref name="keyword"/> stands for, with
    /// <paramref name="bearer"/> as its source.</summary>
    public static TriggeredAbility Build(string keyword, Permanent bearer, Player controller)
    {
        ArgumentNullException.ThrowIfNull(bearer);
        ArgumentNullException.ThrowIfNull(controller);
        return ByName.TryGetValue(keyword, out var entry)
            ? entry.Build(bearer, controller)
            : throw new ArgumentException($"{keyword} is not a keyword trigger built from its bearer.", nameof(keyword));
    }
}
