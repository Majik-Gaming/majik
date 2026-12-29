using System.Collections.Frozen;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Simulation;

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
    private sealed record Entry(
        Func<Permanent, Player, TriggeredAbility>? Build,
        bool OnAnyPermanent,
        Func<Permanent, Player, int, TriggeredAbility>? BuildNumbered = null,
        // The builder a copy of the game uses to carry a firing of it (#6048): the same ability, with the
        // identity the firing had. Only a keyword whose whole behaviour is known to be restored has one.
        Func<Permanent, Player, int?, TriggerIdentity, TriggeredAbility>? BuildRestoring = null);

    private static readonly FrozenDictionary<string, Entry> ByName =
        new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase)
        {
            [Dethrone.Keyword] = new(Dethrone.Build, OnAnyPermanent: false,
                BuildRestoring: static (p, c, _, id) => Dethrone.Build(p, c, id)), // CR 702.105
            [Evolve.Keyword] = new(Evolve.Build, OnAnyPermanent: true,
                BuildRestoring: static (p, c, _, id) => Evolve.Build(p, c, id)), // CR 702.100
            [Myriad.Keyword] = new(Myriad.Build, OnAnyPermanent: false,
                BuildRestoring: static (p, c, _, id) => Myriad.Build(p, c, id)), // CR 702.116
            ["Melee"] = new(Melee.Build, OnAnyPermanent: false, BuildRestoring: static (p, c, _, id) => Melee.Build(p, c, id)), // CR 702.121a
            [ProwessFactory.Keyword] = new(ProwessFactory.Build, OnAnyPermanent: false,
                BuildRestoring: static (p, c, _, id) => ProwessFactory.Build(p, c, id)), // CR 702.108a
            // CR 702.83a — a permanent's: Cathedral of War is a land.
            ["Exalted"] = new(Exalted.Build, OnAnyPermanent: true,
                BuildRestoring: static (p, c, _, id) => Exalted.Build(p, c, id)),
            ["Battle cry"] = new(BattleCry.Build, OnAnyPermanent: false,
                BuildRestoring: static (p, c, _, id) => BattleCry.Build(p, c, id)), // CR 702.91a
            [Bushido.Keyword] = new(null, OnAnyPermanent: false, Bushido.Build,
                static (p, c, value, id) => Bushido.Build(p, c, value!.Value, id)), // CR 702.45a
            [Rampage.Keyword] = new(null, OnAnyPermanent: false, Rampage.Build,
                static (p, c, value, id) => Rampage.Build(p, c, value!.Value, id)), // CR 702.23a
            [Soulshift.Keyword] = new(null, OnAnyPermanent: true, Soulshift.Build,
                static (p, c, value, id) => Soulshift.Build(p, c, value!.Value, id)), // CR 702.46a
            [Renown.Keyword] = new(null, OnAnyPermanent: false, Renown.Build,
                static (p, c, value, id) => Renown.Build(p, c, value!.Value, id)), // CR 702.112a
            [Fabricate.Keyword] = new(null, OnAnyPermanent: true, Fabricate.Build,
                static (p, c, value, id) => Fabricate.Build(p, c, value!.Value, id)), // CR 702.123a
            [Hideaway.Keyword] = new(null, OnAnyPermanent: true, Hideaway.Build,
                static (p, c, value, id) => Hideaway.Build(p, c, value!.Value, id)), // CR 702.75a
            [UndyingFactory.Keyword] = new(static (p, c) => UndyingFactory.BuildFor(p, c), OnAnyPermanent: true,
                BuildRestoring: static (p, c, _, id) => UndyingFactory.BuildFor(p, c, restored: id)), // CR 702.93a
            ["Ingest"] = new(Ingest.Build, OnAnyPermanent: false,
                BuildRestoring: static (p, c, _, id) => Ingest.Build(p, c, id)), // CR 702.115a
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="keyword"/> is one of these.</summary>
    public static bool Has(string keyword) => ByName.ContainsKey(keyword);

    internal static bool RequiresValue(string keyword) =>
        ByName.TryGetValue(keyword, out var entry) && entry.BuildNumbered is not null;

    /// <summary>True when a noncreature permanent that prints <paramref name="keyword"/> has the
    /// trigger too; the others are creature keywords.</summary>
    public static bool IsOnAnyPermanent(string keyword) => ByName.TryGetValue(keyword, out var entry) && entry.OnAnyPermanent;

    /// <summary>The triggered ability <paramref name="keyword"/> stands for, with
    /// <paramref name="bearer"/> as its source.</summary>
    public static TriggeredAbility Build(string keyword, Permanent bearer, Player controller) =>
        Build(keyword, bearer, controller, value: null);

    /// <summary>True when a copy of the game can build <paramref name="keyword"/> again for a firing it carries.</summary>
    internal static bool CanRestore(string keyword) => ByName.TryGetValue(keyword, out var entry) && entry.BuildRestoring is not null;

    internal static void ValidateValue(string keyword, int? value)
    {
        if (RequiresValue(keyword))
        {
            if (value is null or < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, $"{keyword} needs a fixed nonnegative value.");
        }
        else if (value is not null && Has(keyword))
            throw new ArgumentException($"{keyword} does not take a number.", nameof(value));
    }

    internal static TriggeredAbility Build(string keyword, Permanent bearer, Player controller, int? value,
        TriggerIdentity? restored = null)
    {
        ArgumentNullException.ThrowIfNull(bearer);
        ArgumentNullException.ThrowIfNull(controller);
        if (!ByName.TryGetValue(keyword, out var entry))
            throw new ArgumentException($"{keyword} is not a keyword trigger built from its bearer.", nameof(keyword));
        ValidateValue(keyword, value);
        if (restored is { } identity)
            return (entry.BuildRestoring ?? throw new ArgumentException($"{keyword} is not restored by a copy of the game.", nameof(keyword)))(bearer, controller, value, identity);
        return entry.BuildNumbered is { } build ? build(bearer, controller, value!.Value) : entry.Build!(bearer, controller);
    }
}
