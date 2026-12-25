using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Spells of several kinds, each with what its printed characteristics are, so what a line covers is worked
/// out from its own words and not from the engine's filter.</summary>
internal static class SampleSpells
{
    /// <param name="Words">Types, subtypes and colours, as printed.</param>
    /// <param name="Targets">Whether it targets a creature of the other seat, so ward answers it (CR 702.21a).</param>
    private sealed record Sample(string Name, string Mana, bool Targets, params string[] Words);

    private static readonly Sample[] All =
    [
        new("Grizzly Bears", "1G", false, "creature", "green", "bear"),
        new("Metallic Sliver", "1", false, "artifact", "creature", "sliver"),
        new("Pacifism", "1W", true, "enchantment", "white", "aura"),
        new("Shock", "R", true, "instant", "red"),
        new("Divination", "2U", false, "sorcery", "blue"),
        new("Elite Vanguard", "W", false, "creature", "white", "human", "soldier"),
        new("Shivan Dragon", "4RR", false, "creature", "red", "dragon"),
    ];

    /// <param name="Words">The kinds named, any one of which is enough; none for every spell.</param>
    internal sealed record Kind(IReadOnlyList<string> Words, bool YoursOnly, bool Covering = true)
    {
        public Kind Nothing => this with { Covering = false };

        public bool Covers(string[] sample) => Covering && (Words.Count == 0 || Words.Any(word =>
            word.StartsWith("non", StringComparison.Ordinal) ? !sample.Contains(word[3..]) : sample.Contains(word)));

        /// <summary>The kind a subject such as "Instant, sorcery, and Dragon spells you control" names.</summary>
        public static Kind Of(string subject)
        {
            var yours = subject.EndsWith(" you control", StringComparison.Ordinal);
            if (yours) subject = subject[..^" you control".Length];
            var words = subject == "Spells" ? [] : subject[..^" spells".Length].ToLowerInvariant()
                .Replace(", and ", ", ").Replace(" and ", ", ").Split(", ");
            return new Kind(words, yours);
        }
    }

    /// <summary>Each sample cast by you and then by the other seat, countered every way: whether each was countered.</summary>
    public static async Task<List<(string Who, bool Countered)>> CounterAll(TestGame game, Player you, Player foe)
    {
        var results = new List<(string, bool)>();
        foreach (var (caster, yours) in new[] { (you, true), (foe, false) })
        {
            game.SetTurn(caster);
            var other = yours ? foe : you;
            foreach (var sample in All)
            {
                var card = game.Place(caster, sample.Name, ZoneType.Hand);
                object[] targets = sample.Targets ? [CannotBeCounteredGames.Ward(game, other, CannotBeCounteredGames.Warded[0])] : [];
                var spell = await CannotBeCounteredGames.Cast(game, caster, card, sample.Mana, targets);
                results.Add((Label(sample, yours), await CannotBeCounteredGames.CounterEveryWay(game, caster, other, spell)));
                foreach (var seat in game.Players)
                foreach (var permanent in seat.Zones.Battlefield.GetCards().Where(c => targets.Contains(c) || c == card).ToList())
                    ScenarioKit.Leave(game, permanent);
            }
        }
        return results;
    }

    /// <summary>What <see cref="CounterAll"/> finds where <paramref name="kind"/> is protected.</summary>
    public static List<(string Who, bool Countered)> Expected(Kind kind) =>
        [.. new[] { true, false }.SelectMany(yours => All.Select(sample =>
            (Label(sample, yours), !(kind.Covers(sample.Words) && (yours || !kind.YoursOnly)))))];

    public static async Task PlayAll(TestGame game, Player you, Player foe, Kind kind, string because) =>
        (await CounterAll(game, you, foe)).Should().Equal(Expected(kind), because);

    private static string Label(Sample sample, bool yours) => $"{sample.Name} cast by {(yours ? "you" : "the other seat")}";
}
