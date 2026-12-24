using System.Text;
using System.Text.Json;
using Majik.Core.CardData;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>A card the bot never cast or played, and the groups it falls in.</summary>
public sealed record NeverManaged(string Card, string Type, string Reason, CardCoverage Coverage);

/// <summary>The cycle's per-card record and the three never-managed lists made from it.</summary>
public sealed record CoverageReport(
    int Cards, int Played,
    IReadOnlyList<NeverManaged> NeverDrawn,
    IReadOnlyList<NeverManaged> DrawnNeverOffered,
    IReadOnlyList<NeverManaged> OfferedNeverTaken,
    IReadOnlyDictionary<string, CardCoverage> Table)
{
    private const int Examples = 8;

    public static CoverageReport Of(IReadOnlyDictionary<string, CardCoverage> table, ICardRepository cards)
    {
        var never = table.Where(c => c.Value.Played == 0)
            .OrderBy(c => c.Key, StringComparer.Ordinal)
            .ToList();
        var drawn = never.Where(c => c.Value is { Offered: 0, Hand: > 0 }).ToList();
        return new CoverageReport(
            table.Count, table.Count - never.Count,
            never.Where(c => c.Value is { Offered: 0, Hand: 0 }).Select(c => Entry(c, "never drawn")).ToList(),
            drawn.Select(c => Entry(c, WhyNotOffered(c.Key, c.Value))).ToList(),
            never.Where(c => c.Value.Offered > 0).Select(c => Entry(c, c.Value.Weighed == 0
                ? "the bot's own rules dropped every offer"
                : "weighed, never chosen")).ToList(),
            new SortedDictionary<string, CardCoverage>(table.ToDictionary(c => c.Key, c => c.Value), StringComparer.Ordinal));

        NeverManaged Entry(KeyValuePair<string, CardCoverage> card, string reason) =>
            new(card.Key, TypeOf(card.Key), reason, card.Value);

        string TypeOf(string name)
        {
            var type = (cards.GetByName(name)?.TypeLine ?? "").Split("//")[0];
            return new[] { "Land", "Creature", "Planeswalker", "Battle", "Artifact", "Enchantment", "Instant", "Sorcery" }
                .FirstOrDefault(t => type.Contains(t, StringComparison.Ordinal)) ?? "other";
        }

        string WhyNotOffered(string name, CardCoverage card)
        {
            if (card.HeldAtOwnMain == 0) return "never held at its owner's main phase with an empty stack";
            var cost = ManaCost.Parse(cards.GetByName(name)?.ManaCost?.Split("//")[0].Trim() ?? "").TotalValue;
            return card.MostManaWhileHeld < cost
                ? "never had as many mana sources as its mana value"
                : "had the mana sources, never offered";
        }
    }

    public string Serialize() => JsonSerializer.Serialize(this, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    });

    /// <summary>The step summary: counts, then each list in groups of type and reason.</summary>
    public string Markdown()
    {
        var text = new StringBuilder("\n## What the bot did with each card\n\n");
        text.AppendLine($"- cards dealt: {Cards}; cast or played: {Played}; never: {Cards - Played}");
        text.AppendLine($"- never drawn: {NeverDrawn.Count}; drawn but never offered: {DrawnNeverOffered.Count}; "
            + $"offered and never taken: {OfferedNeverTaken.Count}");

        Groups("Never drawn", NeverDrawn, c => c.Type);
        Groups("Drawn, never offered", DrawnNeverOffered, c => $"{c.Type}: {c.Reason}");
        Groups("Offered, never taken", OfferedNeverTaken, c => $"{c.Type}: {c.Reason}");

        var abilities = Table.SelectMany(c => c.Value.Abilities.Select(a => (Card: c.Key, Coverage: c.Value, Ability: a))).ToList();
        text.AppendLine($"\n### Activated and loyalty abilities ({abilities.Count} on dealt cards, "
            + $"{abilities.Count(a => a.Ability.Offered > 0)} offered, {abilities.Count(a => a.Ability.Used > 0)} used)\n");
        Abilities("Offered, never used", abilities.Where(a => a.Ability is { Offered: > 0, Used: 0 }),
            a => $"{a.Kind}: {(a.Weighed == 0 ? "the bot's own rules dropped every offer" : "weighed, never chosen")}");
        Abilities("Card played, ability never offered",
            abilities.Where(a => a.Ability.Offered == 0 && a.Coverage.Played > 0), a => a.Kind);
        return text.ToString();

        void Groups(string title, IReadOnlyList<NeverManaged> list, Func<NeverManaged, string> key)
        {
            text.AppendLine($"\n### {title} ({list.Count})\n");
            foreach (var group in list.GroupBy(key).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
                Line(group.Key, group.Select(c => c.Card).ToList());
        }

        void Abilities(string title, IEnumerable<(string Card, CardCoverage Coverage, AbilityCoverage Ability)> list,
            Func<AbilityCoverage, string> key)
        {
            var all = list.ToList();
            text.AppendLine($"\n#### {title} ({all.Count})\n");
            foreach (var group in all.GroupBy(a => key(a.Ability)).OrderByDescending(g => g.Count())
                         .ThenBy(g => g.Key, StringComparer.Ordinal).Take(25))
                Line(group.Key, group.Select(a => a.Card).ToList());
        }

        void Line(string key, List<string> names) =>
            text.AppendLine($"- {key}: {names.Count} (e.g. {string.Join("; ", names.Take(Examples))})");
    }
}
