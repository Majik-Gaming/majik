using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class TopBattlefieldObserver
{
    private readonly TestGame _game;
    private readonly Player _you;
    private readonly string _words;
    private readonly DecisionLog _questions;
    private readonly List<CardRevealedEvent> _reveals;
    private readonly List<CardMovedEvent> _moves;
    private readonly ICard[] _prefix;
    private readonly ICard[] _shownForEntry;
    private readonly ICard[] _eligible;
    private readonly ICard[] _entries;
    private readonly ICard[] _rest;
    private readonly ICard[] _outside;
    private readonly ICard? _toHand;
    private readonly bool _all;
    private readonly bool _optional;
    private readonly int _max;
    private readonly bool _asksForOne;
    private readonly int? _total;
    private readonly bool _before;
    private readonly bool _after;
    private readonly bool _with;

    [GeneratedRegex(@"(?:look at|reveal) (?:(?:the top (?<count>\w+) cards of your library)|(?<count>that many) cards from the top of your library)(?:, where X is (?<where>[^.]+))?\.", RegexOptions.IgnoreCase)]
    private static partial Regex Look();

    [GeneratedRegex(@"(?:(?<may>You may put)|[Pp]ut) (?:(?<cap>up to \w+)|(?<all>all)|(?<any>any number of))? ?(?<noun>(?:an? )?(?:creature|non-Human creature|land(?: and/or legendary permanent)?|permanent|planeswalker|artifact(?: and/or creature)?|noncreature, nonland permanent|Goblin creature|Dinosaur creature|Aura|Equipment)) cards?(?: with (?<measure>total mana value|mana value|power) (?<bound>\d+|X) or (?<direction>less|greater))? (?:from among them|revealed this way) onto the battlefield")]
    private static partial Regex Picks();

    internal static bool Reads(string words) => Look().IsMatch(words) && Picks().IsMatch(Placement(words));

    internal static string? Witness(string words) => Reads(words) ? Witness(Picks().Match(Placement(words))) : null;

    private static string Placement(string words)
    {
        var look = Look().Match(words);
        var tail = words[(look.Index + look.Length)..].TrimStart();
        const string first = "You may put one of them into your hand. Then ";
        return tail.StartsWith(first, StringComparison.Ordinal) ? tail[first.Length..] : tail;
    }

    internal static void Stock(TestGame game, Player you, string words)
    {
        if (words.Contains("differently named lands", StringComparison.Ordinal))
            foreach (var land in new[] { "Forest", "Forest", "Plains", "Island", "Mountain" }) game.Place(you, land);
        if (words.Contains("legendary permanent cards", StringComparison.Ordinal)) game.Place(you, "Isamaru, Hound of Konda");
        var library = (Zone)you.Zones.Library;
        var previous = library.CardsView.ToArray();
        var pick = Picks().Match(Placement(words));
        var witness = Witness(pick);
        var miss = witness == "Forest" ? "Opt" : "Island";
        if (pick.Groups["measure"].Value == "power") miss = "Hill Giant";
        if (pick.Groups["measure"].Value is "mana value" or "total mana value" && witness == "Centaur Courser") miss = "Hill Giant";
        // Two leftover cards make a mistaken player-order prompt observable even at X = 3.
        string[] stock = pick.Groups["all"].Success && words.EndsWith("in a random order", StringComparison.Ordinal)
            ? [witness, "Opt", "Shock", witness, miss, witness, "Forest", "Opt"]
            : words.Contains("Then put any number of land cards", StringComparison.Ordinal)
            ? ["Island", "Forest", "Opt", "Plains", "Mountain", "Shock", "Forest", "Opt"]
            : words.Contains(" Elf card", StringComparison.Ordinal)
                ? ["Forest", "Opt", "Llanowar Elves", "Island", "Shock", "Plains", "Forest", "Opt"]
                : witness == "Domri, Anarch of Bolas"
                    ? [witness, "Opt", "Forest", "Shock", "Island", "Mountain", "Swamp", "Opt"]
                    : [witness, miss, witness, "Opt", witness, miss, witness, "Plains", "Shock", "Island"];
        library.ReorderLibraryTop([.. stock.Select(name => game.Place(you, name, ZoneType.Library)), .. previous]);
    }

    private static string Witness(Match pick)
    {
        var noun = pick.Groups["noun"].Value;
        var measure = pick.Groups["measure"].Value;
        var bound = pick.Groups["bound"].Value;
        return noun switch
        {
            "a land" or "land" or "land and/or legendary permanent" => "Forest",
            "a non-Human creature" => "Grizzly Bears",
            "planeswalker" => "Domri, Anarch of Bolas",
            "noncreature, nonland permanent" or "artifact" or "artifact and/or creature" => "Sol Ring",
            "Goblin creature" => "Goblin Piker",
            "Dinosaur creature" => "Thrash of Raptors",
            "Aura" => "Wild Growth",
            "a permanent" or "permanent" when bound == "X" => "Forest",
            "a creature" or "creature" when measure == "power" => "Spined Wurm",
            "a creature" or "creature" when bound == "X" => "Ornithopter",
            "a creature" or "creature" => "Centaur Courser",
            "Equipment" => "Bonesplitter",
            _ => "Grizzly Bears",
        };
    }

    internal TopBattlefieldObserver(TestGame game, Player you, string words, int x, int? count,
        DecisionLog questions, List<CardRevealedEvent> reveals, List<CardMovedEvent> moves)
    {
        (_game, _you, _words, _questions, _reveals, _moves) = (game, you, words, questions, reveals, moves);
        var look = Look().Match(words);
        var pick = Picks().Match(Placement(words));
        var number = look.Groups["count"].Value;
        var seen = count ?? (look.Groups["where"].Value == "the number of differently named lands you control"
            ? you.Zones.Battlefield.CardsView.Where(card => card.HasType(CardType.Land)).Select(card => card.Name).Distinct().Count()
            : Number(number, x));
        var library = you.Zones.Library.CardsView.ToArray();
        _prefix = library.Take(seen).ToArray();
        _outside = library.Skip(seen).ToArray();
        _before = words.Contains("You may put one of them into your hand. Then ", StringComparison.Ordinal);
        _after = words.Contains("If you don't, put a card", StringComparison.Ordinal);
        _with = words.Contains("and up to one Elf card", StringComparison.Ordinal);
        _toHand = _before ? _prefix.LastOrDefault(card => !card.HasType(CardType.Land)) ?? _prefix.LastOrDefault()
            : _with ? _prefix.LastOrDefault(card => card.Subtypes.Contains(CardSubtype.Elf)) : null;
        _shownForEntry = _prefix.Where(card => !_before || card != _toHand).ToArray();
        _eligible = _shownForEntry.Where(card => Qualifies(card, pick, x)).ToArray();
        _all = pick.Groups["all"].Success;
        _optional = !_all && (pick.Groups["may"].Success || pick.Groups["any"].Success || pick.Groups["cap"].Success);
        _max = _all || pick.Groups["any"].Success ? _eligible.Length
            : pick.Groups["cap"].Success ? Number(pick.Groups["cap"].Value[6..], x) : 1;
        // "Any number" of several cards is a pick of several, however few of them qualify.
        _asksForOne = (pick.Groups["any"].Success ? _prefix.Length : _max) == 1;
        _total = pick.Groups["measure"].Value == "total mana value" ? Number(pick.Groups["bound"].Value, x) : null;
        var total = _total ?? int.MaxValue;
        var candidates = _eligible.Where(card => !_with || card != _toHand).ToArray();
        _entries = candidates.Where(card =>
        {
            var cost = SpellManaValue.Of(card);
            if (cost > total) return false;
            total -= cost;
            return true;
        }).Take(_max).ToArray();
        if (_after && _entries.Length == 0) _toHand = _prefix.LastOrDefault();
        _rest = _prefix.Except(_entries).Where(card => card != _toHand).ToArray();
    }

    internal int CardsToHand => (_toHand is null ? 0 : 1)
        + (_words.EndsWith("the rest into your hand", StringComparison.Ordinal) ? _rest.Length : 0);

    private static bool Qualifies(ICard card, Match pick, int x)
    {
        var noun = pick.Groups["noun"].Value;
        if (noun.StartsWith("a ", StringComparison.Ordinal)) noun = noun[2..];
        if (noun.StartsWith("an ", StringComparison.Ordinal)) noun = noun[3..];
        var creature = card.HasType(CardType.Creature);
        var land = card.HasType(CardType.Land);
        var permanent = card.CardTypes.Any(type => type is CardType.Artifact or CardType.Battle or CardType.Creature
            or CardType.Enchantment or CardType.Land or CardType.Planeswalker);
        var matches = noun switch
        {
            "creature" => creature,
            "land" => land,
            "permanent" => permanent,
            "planeswalker" => card.HasType(CardType.Planeswalker),
            "artifact" => card.HasType(CardType.Artifact),
            "artifact and/or creature" => card.HasType(CardType.Artifact) || creature,
            "land and/or legendary permanent" => land || permanent && card.Supertypes.Contains(CardSupertype.Legendary),
            "noncreature, nonland permanent" => permanent && !creature && !land,
            "non-Human creature" => creature && !card.Subtypes.Contains(CardSubtype.Human),
            "Goblin creature" => creature && card.Subtypes.Contains(CardSubtype.Goblin),
            "Dinosaur creature" => creature && card.Subtypes.Contains(CardSubtype.Dinosaur),
            "Aura" => card.Subtypes.Contains(CardSubtype.Aura),
            "Equipment" => card.Subtypes.Contains(CardSubtype.Equipment),
            _ => throw new ArgumentException($"The game needs a library witness for {noun}."),
        };
        if (!matches || !pick.Groups["bound"].Success) return matches;
        var bound = Number(pick.Groups["bound"].Value, x);
        if (pick.Groups["measure"].Value != "power") return SpellManaValue.Of(card) <= bound;
        return card is Permanent p && p.CardPowerAndToughness() is { Power: var power }
            && (pick.Groups["direction"].Value == "greater" ? power >= bound : power <= bound);
    }

    private static int Number(string words, int x) => words switch
    {
        "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8,
        "nine" => 9, "ten" => 10, "X" => x, "that many" => x,
        _ => int.Parse(words, CultureInfo.InvariantCulture),
    };

    internal void Queue()
    {
        var script = _game.Script(_you);
        // An instruction for one card asks a single pick, which shows every card of the prefix beside the ones that can be taken.
        void One(Func<IReadOnlyList<ICard>, ICard?> pick)
        {
            if (_words.Contains("reveal ", StringComparison.OrdinalIgnoreCase)) script.QueueFromRevealed((_, options) => pick(options));
            else script.QueueLibraryPick(pick);
        }
        void Hand() => One(options => options.FirstOrDefault(card => card == _toHand));
        // The instructions ask in printed order (CR 608.2c): "Then" puts the hand card before the entry.
        if (_before) Hand();
        if (AsksForEntry && _asksForOne) One(options => options.FirstOrDefault(_entries.Contains));
        if (_with || _after && _entries.Length == 0) Hand();
        var prior = script.OtherDeclarativeChoice;
        script.OtherDeclarativeChoice = request =>
        {
            if (request is { Kind: ChoiceKind.PickN, Shown: { } shown } && shown.Any(_prefix.Contains))
                return request.Candidates.OfType<ICard>().Where(_entries.Contains).Take(request.Max).ToArray();
            if (request.Kind == ChoiceKind.Order && request.Intent.HasAny(BotIntent.LibraryReorder)
                && request.Candidates.OfType<ICard>().All(_prefix.Contains))
                return request.Candidates.Reverse().ToArray();
            return prior?.Invoke(request);
        };
    }

    private bool AsksForEntry => !_all && _max > 0 && _eligible.Length > (_optional ? 0 : 1);

    // The question for the entry, asked as a single pick or as a pick of several. The hand card has a question of its own.
    private (IReadOnlyList<ICard>? Shown, IReadOnlyList<ICard> Options, int AtLeast, int AtMost)[] EntryQuestions() =>
        [.. _questions.Entries.Select(entry => entry.Decision)
            .Where(asked => asked.For == _you && asked.Context.Reason is DecisionReason.LookedAt or DecisionReason.FromRevealed
                && !asked.Context.Prompt.StartsWith("Choose ", StringComparison.Ordinal))
            .Select(asked => asked switch
            {
                ChooseSome<ICard> some => (some.Shown, some.Options, some.AtLeast, some.AtMost),
                ChooseOne<ICard> one => (one.Shown, one.Options, one.Optional ? 0 : 1, 1),
                _ => throw new InvalidOperationException($"Unexpected question {asked}."),
            })];

    internal void Check(int times)
    {
        var picks = EntryQuestions();
        var moved = _moves.Where(move => move.FromZone == ZoneType.Library && _prefix.Contains(move.ArrivedCard)).ToArray();
        if (times == 0)
        {
            Assert.Empty(picks);
            Assert.Empty(moved);
            return;
        }
        if (!AsksForEntry) Assert.Empty(picks);
        else
        {
            var pick = Assert.Single(picks);
            Assert.Equal(_shownForEntry, pick.Shown);
            Assert.Equal(_eligible, pick.Options);
            Assert.Equal(_optional ? 0 : 1, pick.AtLeast);
            Assert.Equal(Math.Min(_eligible.Length, _max), pick.AtMost);
        }

        var entries = moved.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        Assert.Equal(_entries, entries.Select(move => move.ArrivedCard));
        if (entries.Length > 1)
        {
            Assert.NotNull(entries[0].Simultaneous);
            Assert.All(entries, entry => Assert.Same(entries[0].Simultaneous, entry.Simultaneous));
        }
        if (_words.Contains("battlefield tapped", StringComparison.Ordinal))
            Assert.All(_entries, card => Assert.True(((Permanent)card).IsTapped));

        if (_toHand is not null) Assert.Equal(ZoneType.Hand, _toHand.Zone);
        var chosenBottom = _words.EndsWith("in any order", StringComparison.Ordinal);
        var randomBottom = _words.EndsWith("in a random order", StringComparison.Ordinal);
        var destination = chosenBottom || randomBottom ? ZoneType.Library
            : _words.EndsWith("into your hand", StringComparison.Ordinal) ? ZoneType.Hand : ZoneType.Graveyard;
        if (destination == ZoneType.Graveyard && _game.Players.Any(player => player.Zones.Battlefield.CardsView
            .Any(card => card.Name == ScenarioKit.GraveyardReplacement))) destination = ZoneType.Exile;
        Assert.All(_rest, card => Assert.Equal(destination, card.Zone));
        Assert.Equal(_outside, _you.Zones.Library.CardsView.Take(_outside.Length));
        if (chosenBottom) Assert.Equal(_rest.Reverse(), _you.Zones.Library.CardsView.Skip(_outside.Length));
        if (randomBottom)
            Assert.DoesNotContain(_questions.Entries, entry => entry.Decision is ChooseOrder<ICard> order
                && order.For == _you && order.Context.Reason == DecisionReason.ReorderLibrary);
        var publicReveal = _reveals.Where(reveal => reveal.Player == _you && reveal.From == ZoneType.Library && reveal.Viewers is null);
        Assert.Equal(_words.Contains("Reveal ", StringComparison.OrdinalIgnoreCase) ? _prefix : [], publicReveal.Select(reveal => reveal.Card));
    }
}
