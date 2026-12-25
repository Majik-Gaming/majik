using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>A generated deck and the format its game is played in.</summary>
public sealed record BotPlayDeck(string Name, GameFormat Format, IReadOnlyList<DeckListEntry> List);

/// <summary>The decks of one cycle.</summary>
/// <param name="Refused">"card: refused at N seats: why", for a card the deck check refuses.</param>
/// <param name="Missing">"card: why" for a playable card that no deck holds. Any entry fails the
/// run.</param>
public sealed record BotPlayDecks(
    IReadOnlyList<BotPlayDeck> Commander,
    IReadOnlyList<BotPlayDeck> TwoPlayer,
    IReadOnlyList<string> Refused,
    IReadOnlyList<string> Missing)
{
    public IEnumerable<BotPlayDeck> All => Commander.Concat(TwoPlayer);

    /// <summary>The same decks with <paramref name="prefix"/> before each name.</summary>
    public BotPlayDecks Named(string prefix)
    {
        IReadOnlyList<BotPlayDeck> Prefixed(IReadOnlyList<BotPlayDeck> of) =>
            of.Select(d => d with { Name = prefix + d.Name }).ToList();
        return this with { Commander = Prefixed(Commander), TwoPlayer = Prefixed(TwoPlayer) };
    }

    public IReadOnlySet<string> Dealt => All.SelectMany(d => d.List).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// Legal decks from the playable cards only, so that every playable card is in at least one deck of a
/// cycle: Commander decks for four seats, and 60-card singleton decks for two (which also hold the
/// cards Commander bans). Everything follows from the pool and the cycle seed.
/// </summary>
public static class DeckGenerator
{
    private const int CommanderSeats = 4;
    private const int CommanderLands = 37;
    private const int CommanderNonlands = 99 - CommanderLands;
    private const int MaxRefillPasses = 3;

    private static readonly string[] RampCards =
    [
        "Sol Ring", "Arcane Signet", "Mind Stone", "Fellwar Stone", "Thought Vessel", "Commander's Sphere",
        "Wayfarer's Bauble", "Rampant Growth", "Cultivate", "Kodama's Reach",
    ];

    private static readonly (string Name, ColorSet Color)[] Basics =
    [
        ("Plains", ColorSet.White), ("Island", ColorSet.Blue), ("Swamp", ColorSet.Black),
        ("Mountain", ColorSet.Red), ("Forest", ColorSet.Green),
    ];

    private const string ColourlessBasic = "Wastes";

    private static readonly ColorSet[] Colours =
        [ColorSet.White, ColorSet.Blue, ColorSet.Black, ColorSet.Red, ColorSet.Green];

    /// <summary>The engine's playable pool: every card the seed data holds that nothing refuses
    /// by name (<see cref="CardImplementation.RefusalOf(string?)"/>).</summary>
    public static IReadOnlyList<CardEntity> PlayablePool(ICardRepository cards)
    {
        var rows = cards.Search(null, implementedOnly: false, int.MaxValue);
        var names = rows.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        // A row "X // X" beside the row "X" is the reversible printing of that card, not another card.
        return rows
            .Where(c => !(c.Name.Split(" // ") is [var front, var back] && front == back && names.Contains(front)))
            .Where(c => CardImplementation.RefusalOf(c.Name) is null)
            .ToList();
    }

    /// <param name="check">The deck check; the engine's admission check by default.</param>
    /// <param name="wanted">The cards the decks are for, filled up from the whole pool; every card
    /// by default.</param>
    public static BotPlayDecks Generate(IReadOnlyList<CardEntity> pool, ICardRepository cards, int cycleSeed,
        Func<IReadOnlyList<DeckListEntry>, GameFormat, int, IReadOnlyList<DeckProblem>>? check = null,
        IReadOnlySet<string>? wanted = null)
    {
        check ??= (list, format, seats) => DeckCheck.Problems(list, [], format, cards, seats);
        var sorted = pool.DistinctBy(c => c.Name).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        var refused = new List<string>();
        var missing = new List<string>();

        var commander = new Cycle(sorted.Where(c => Allows(c, GameFormat.Commander)).ToList(), cycleSeed, wanted);
        var commanderDecks = commander.Run(Commander, check, CommanderSeats, refused, missing);

        var two = new Cycle(sorted.Where(c => Allows(c, GameFormat.Legacy) || Allows(c, GameFormat.Vintage)).ToList(),
            unchecked(cycleSeed * 31 + 1), wanted);
        var twoDecks = two.Run(TwoPlayer, check, seats: 2, refused, missing);

        // Refused at one seat count and dealt at another is reported; dealt at none fails the run.
        var dealt = commanderDecks.Concat(twoDecks).SelectMany(d => d.List).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        missing.AddRange(refused.Where(r => !dealt.Contains(r[..r.IndexOf(": refused at", StringComparison.Ordinal)])));

        missing.AddRange(sorted
            .Where(c => wanted?.Contains(c.Name) ?? true)
            .Where(c => !Allows(c, GameFormat.Commander) && !Allows(c, GameFormat.Legacy) && !Allows(c, GameFormat.Vintage))
            .Select(c => $"{c.Name}: no format a deck is generated for has it"));
        return new BotPlayDecks(commanderDecks, twoDecks, refused, missing);
    }

    private static bool Allows(CardEntity card, GameFormat format) =>
        card.LegalityIn(format) is CardLegality.Legal or CardLegality.Restricted
        && IsDeckCard(card);

    private static bool IsDeckCard(CardEntity card)
    {
        var type = card.TypeLine ?? "";
        return !type.Contains("Token", StringComparison.Ordinal)
            && !type.Contains("Attraction", StringComparison.Ordinal)
            && new[] { "Instant", "Sorcery", "Creature", "Artifact", "Enchantment", "Planeswalker", "Land", "Battle", "Kindred" }
                .Any(t => type.Contains(t, StringComparison.Ordinal));
    }

    private static string FrontType(CardEntity card) => (card.TypeLine ?? "").Split("//")[0];
    private static bool IsLand(CardEntity card) => FrontType(card).Contains("Land", StringComparison.Ordinal);
    private static bool IsCreature(CardEntity card) => FrontType(card).Contains("Creature", StringComparison.Ordinal);

    internal static bool IsFillerBasic(string name) =>
        name == ColourlessBasic || Basics.Any(b => b.Name == name);

    private static int Count(ColorSet set) => Colours.Count(c => (set & c) != 0);

    private static ColorSet IdentityOf(CardEntity card) => card.Identity;

    private delegate BotPlayDeck? Build(Cycle cycle, CardEntity target, int number);

    private sealed class Cycle
    {
        private readonly Dictionary<string, CardEntity> _pool;
        /// <summary>The pool in the order of this cycle's seed.</summary>
        private readonly List<CardEntity> _order;
        private readonly Dictionary<string, int> _rank;
        private readonly HashSet<string> _uncovered;

        public Cycle(List<CardEntity> pool, int seed, IReadOnlySet<string>? wanted)
        {
            _order = pool.ToList();
            new GameRandom(seed).Shuffle(_order);
            _pool = pool.ToDictionary(c => c.Name, StringComparer.Ordinal);
            _rank = _order.Select((c, i) => (c.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
            _uncovered = _order.Where(c => !IsFillerBasic(c.Name) && (wanted?.Contains(c.Name) ?? true)).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        }

        public IReadOnlyList<CardEntity> Order => _order;
        public bool Holds(string name) => _pool.ContainsKey(name);
        public CardEntity? Find(string name) => _pool.GetValueOrDefault(name);

        /// <summary>The uncovered cards inside <paramref name="identity"/>, widest identity first.</summary>
        public List<CardEntity> Uncovered(ColorSet identity) => _uncovered.Select(n => _pool[n])
            .Where(c => IdentityOf(c).IsWithin(identity))
            .OrderByDescending(c => Count(IdentityOf(c))).ThenBy(c => _rank[c.Name]).ToList();

        public bool IsUncovered(string name) => _uncovered.Contains(name);

        public List<BotPlayDeck> Run(Build build, Func<IReadOnlyList<DeckListEntry>, GameFormat, int, IReadOnlyList<DeckProblem>> check,
            int seats, List<string> refused, List<string> missing)
        {
            var decks = new List<BotPlayDeck>();
            var passes = 0;
            while (_uncovered.Count > 0)
            {
                var target = Uncovered((ColorSet)31)[0];
                var deck = build(this, target, decks.Count + 1);
                if (deck is null)
                {
                    _uncovered.Remove(target.Name);
                    missing.Add($"{target.Name}: no deck of {seats} seats could hold it");
                    continue;
                }
                var problems = check(deck.List, deck.Format, seats);
                if (problems.Count > 0)
                {
                    // A card the check refuses is out of the pool and the deck is built again.
                    var cards = problems.Where(p => p.CardName is { } n && Holds(n) && !IsFillerBasic(n)).ToList();
                    if (cards.Count == 0 || ++passes > MaxRefillPasses)
                        throw new InvalidOperationException($"Generated deck {deck.Name} is refused at {seats} seats: "
                            + string.Join("; ", problems.Select(p => p.Message)));
                    foreach (var group in cards.GroupBy(p => p.CardName!, StringComparer.Ordinal))
                    {
                        refused.Add($"{group.Key}: refused at {seats} seats: {group.First().Message}");
                        Remove(group.Key);
                    }
                    continue;
                }
                passes = 0;
                decks.Add(deck);
                foreach (var entry in deck.List) _uncovered.Remove(entry.Name);
            }
            return decks;
        }

        private void Remove(string name)
        {
            _uncovered.Remove(name);
            _pool.Remove(name);
            _order.RemoveAll(c => c.Name == name);
        }
    }

    private static BotPlayDeck? Commander(Cycle cycle, CardEntity target, int number)
    {
        var commander = cycle.Order
            .Where(c => DeckValidator.CanBeCommander(c) && IdentityOf(target).IsWithin(IdentityOf(c)))
            // An uncovered legend first, the target itself before another, then the fewest extra colours.
            .OrderByDescending(c => cycle.IsUncovered(c.Name))
            .ThenByDescending(c => c.Name == target.Name)
            .ThenBy(c => Count(IdentityOf(c)))
            .FirstOrDefault();
        if (commander is null) return null;

        var identity = IdentityOf(commander);
        var deck = new List<CardEntity>();
        var taken = new HashSet<string>(StringComparer.Ordinal) { commander.Name };

        var uncovered = cycle.Uncovered(identity);
        if (target.Name != commander.Name) uncovered.Insert(0, target);

        var lands = Take(uncovered.Where(IsLand), 10, taken);
        var nonlands = new List<CardEntity>();
        var ramp = RampCards.Select(cycle.Find).OfType<CardEntity>()
            .Where(c => IdentityOf(c).IsWithin(identity)).ToList();
        if (!IsLand(target)) nonlands.AddRange(Take([target], 1, taken));
        nonlands.AddRange(Take(ramp, 6, taken));
        Fill(cycle, identity, uncovered.Where(c => !IsLand(c)).ToList(), nonlands, taken,
            size: CommanderNonlands, creatures: commander is var c0 && IsCreature(c0) ? 24 : 25);
        if (nonlands.Count < CommanderNonlands) return null;

        deck.AddRange(nonlands);
        deck.AddRange(lands);
        var basics = BasicLands(cycle, identity, deck.Append(commander), 99 - deck.Count);
        if (basics is null) return null;

        var list = new List<DeckListEntry> { new(commander.Name, 1, IsCommander: true) };
        list.AddRange(deck.Select(c => new DeckListEntry(c.Name, 1)));
        list.AddRange(basics);
        return new BotPlayDeck($"C{number:000}", GameFormat.Commander, list);
    }

    private static BotPlayDeck? TwoPlayer(Cycle cycle, CardEntity target, int number)
    {
        const int size = 60, landCount = 24;
        var colours = IdentityOf(target);
        while (Count(colours) < 2)
        {
            var more = Colours.Where(c => (colours & c) == 0)
                .OrderByDescending(c => cycle.Uncovered(c).Count(card => IdentityOf(card) == c)).First();
            colours |= more;
        }
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var uncovered = cycle.Uncovered(colours);
        uncovered.Insert(0, target);

        var lands = Take(uncovered.Where(IsLand), 6, taken);
        var nonlands = Take(uncovered.Where(c => c.Name == target.Name && !IsLand(c)), 1, taken);
        Fill(cycle, colours, uncovered.Where(c => !IsLand(c)).ToList(), nonlands, taken,
            size: size - landCount, creatures: 14);
        if (nonlands.Count < size - landCount) return null;

        var deck = nonlands.Concat(lands).ToList();
        var basics = BasicLands(cycle, colours, deck, size - deck.Count);
        if (basics is null) return null;

        var list = deck.Select(c => new DeckListEntry(c.Name, 1)).Concat(basics).ToList();
        var format = deck.All(c => Allows(c, GameFormat.Legacy)) ? GameFormat.Legacy : GameFormat.Vintage;
        return new BotPlayDeck($"T{number:000}", format, list);
    }

    private static List<CardEntity> Take(IEnumerable<CardEntity> from, int count, HashSet<string> taken)
    {
        var picked = new List<CardEntity>();
        foreach (var card in from)
        {
            if (picked.Count == count) break;
            if (taken.Add(card.Name)) picked.Add(card);
        }
        return picked;
    }

    /// <summary>Uncovered creatures up to <paramref name="creatures"/>, topped up with cheap covered
    /// ones so Auras and Equipment have hosts; then anything uncovered, then anything.</summary>
    private static void Fill(Cycle cycle, ColorSet identity, List<CardEntity> uncovered, List<CardEntity> into,
        HashSet<string> taken, int size, int creatures)
    {
        int Need() => Math.Min(creatures - into.Count(IsCreature), size - into.Count);
        var others = cycle.Order.Where(c => !IsLand(c) && IdentityOf(c).IsWithin(identity));
        into.AddRange(Take(uncovered.Where(IsCreature), Math.Max(Need(), 0), taken));
        into.AddRange(Take(others.Where(c => IsCreature(c) && (c.Cmc ?? 0) <= 3), Math.Max(Need(), 0), taken));
        into.AddRange(Take(uncovered, size - into.Count, taken));
        into.AddRange(Take(others, size - into.Count, taken));
    }

    /// <summary><paramref name="count"/> basic lands in the proportion of the deck's mana symbols.
    /// Null when the pool has no basic land for the identity.</summary>
    private static List<DeckListEntry>? BasicLands(Cycle cycle, ColorSet identity, IEnumerable<CardEntity> deck, int count)
    {
        var colours = Basics.Where(b => (identity & b.Color) != 0 && cycle.Holds(b.Name)).ToList();
        if (colours.Count == 0)
            return cycle.Holds(ColourlessBasic) ? [new DeckListEntry(ColourlessBasic, count)] : null;

        var pips = colours.Select(b => 1 + deck.Sum(c => (c.ManaCost ?? "").Count(l => ColorSets.OfLetter(l) == b.Color))).ToArray();
        var total = pips.Sum();
        var share = pips.Select(p => p * count / total).ToArray();
        for (var i = 0; share.Sum() < count; i = (i + 1) % share.Length) share[i]++;
        return colours.Select((b, i) => new DeckListEntry(b.Name, share[i])).Where(e => e.Count > 0).ToList();
    }
}
