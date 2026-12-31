using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Arrange eligible cards, a near miss, and an eligible card just beyond the printed prefix.</summary>
internal sealed partial class TopTakeObserver
{
    [GeneratedRegex(@"\b(?<verb>[Ll]ook at|[Rr]eveal) the top (?<count>\w+) cards of your library\. You may (?:reveal|put) an? (?<kind>[^.]+?) card from among them(?: and put (?:it|that card))? into your hand\. (?:Then )?(?:[Pp]ut the rest on the bottom of your library in (?<order>any order|a random order)|[Pp]ut the rest into your graveyard)(?:\. If you didn't put a card into your hand this way, [^.]+)?")]
    private static partial Regex Printed();

    [GeneratedRegex(@"\b[Ll]ook at the top card of your library\. If (?:it's an? (?<kind>[^.]+?) card|that card is (?<kind>snow)), you may reveal it and put it into your hand(?:\. If you don't put (?:it|the card) into your hand, (?<rest>(?:you may )?put it (?:into your graveyard|on the bottom of your library)))?")]
    private static partial Regex Single();

    internal static Match Match(string words) => Printed().Match(words) is { Success: true } prefix
        ? prefix : Single().Match(words);
    internal static bool Reads(string words) => Match(words) is { Success: true } read
        && read.Length == words.TrimEnd('.').Length && Witnesses(words).Length > 0;

    internal static string[] Witnesses(string words)
    {
        var kinds = Kinds(Match(words));
        if (kinds is ["historic"]) return ["Memnite", "Isamaru, Hound of Konda", "The Birth of Meletis"];
        var witnesses = kinds.Select(Witness).ToArray();
        return witnesses.Any(name => name is null) ? [] : [.. witnesses.OfType<string>()];
    }
    private static string[] Kinds(Match printed) => printed.Groups["kind"].Value.Split([", or ", ", ", " or "], StringSplitOptions.None);

    internal static string? Witness(string kind) => kind switch
    {
        "artifact" or "historic" or "colorless" => "Memnite",
        "permanent" or "creature" or "green" => "Grizzly Bears",
        "enchantment" or "Aura" => "Pacifism",
        "land" or "Forest" => "Forest",
        "snow" => "Snow-Covered Forest", "Mount" => "Trained Arynx", "Zombie" => "Walking Corpse",
        "Swamp" => "Swamp", "Mountain" => "Mountain", "Island" => "Island", "Plains" => "Plains",
        "Human" or "Soldier" or "white" => "Elite Vanguard",
        "instant" or "red" => "Lightning Bolt",
        "sorcery" or "blue" => "Divination",
        "black" => "Duress",
        "Dragon" => "Shivan Dragon",
        "Dinosaur" => "Colossal Dreadmaw",
        "Goblin" or "Warrior" => "Goblin Piker",
        "Elf" => "Llanowar Elves",
        "Elemental" => "Air Elemental",
        "Kithkin" => "Goldmeadow Stalwart",
        "Merfolk" => "Merfolk Looter",
        "Equipment" => "Bonesplitter",
        "Pirate" => "Sailor of Means", "Vehicle" => "Smuggler's Copter", "Dwarf" => "Dwarven Miner",
        "Hero" => "Spider-Man 2099, Miguel O'Hara",
        "Mutant" => "Aeromunculus", "Ninja" => "Ninja of the Deep Hours",
        "Turtle" => "Horned Turtle", "legendary Turtle" => "Archelos, Lagoon Mystic",
        "Bat" => "Gloomhunter", "Bird" => "Storm Crow", "Mouse" => "Heartfire Hero", "Rabbit" => "Vizzerdrix",
        "Ally" => "Hada Freeblade", "Lesson" => "Environmental Sciences", "Saga" => "The Birth of Meletis",
        "Shrine" => "Honden of Infinite Rage", "Tyvar" => "Tyvar Kell", "planeswalker" => "Garruk Wildspeaker",
        "Knight" => "White Knight", "legendary creature" => "Isamaru, Hound of Konda",
        "legendary artifact" => "Spear of Heliod", "Human creature" => "Elite Vanguard",
        "basic Plains" => "Plains", "Spacecraft" => "Atmospheric Greenhouse",
        _ => null,
    };

    internal static int Count(Match printed, int? x = null) => printed.Groups["count"].Value switch
    {
        "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8,
        "" => 1, "nine" => 9, "ten" => 10, "X" when x is { } announced => announced,
        _ => throw new ArgumentException($"Missing count in {printed.Value}."),
    };

    // These whole-card line games call Check, which requires a public reveal from the library.
    internal static bool ProvesLibraryReveal(string card) =>
        EmbeddedCardRepository.Shared.GetByName(card) is { } row
        && CardImplementation.RefusalOf(card) is null
        && WholeCards.WholeCards.LinesOf(card).Any(line =>
            Match(line.Text) is { Success: true } look && Witnesses(look.Value).Length > 0
            && line.Family is InstructionSpellFamily or SimpleActivationFamily or TriggeredLineFamily
            && WholeCards.WholeCards.LineGames.TryGetValue(line.Family.Name, out var game) && game.CanPlay(row.Name));

    internal static IEnumerable<string> Mutations(string line)
    {
        var match = Match(line);
        if (!match.Success) yield break;
        string Replace(Group group, string replacement) => line[..group.Index] + replacement + line[(group.Index + group.Length)..];
        string Spelled(int count) => count switch
        {
            2 => "two", 3 => "three", 4 => "four", 5 => "five", 6 => "six", 7 => "seven",
            8 => "eight", 9 => "nine", 10 => "ten", _ => throw new ArgumentOutOfRangeException(nameof(count)),
        };

        var count = Count(match, x: 3);
        if (count is > 1 and < 10) yield return Replace(match.Groups["count"], Spelled(count + 1));
        if (count > 2) yield return Replace(match.Groups["count"], Spelled(count - 1));
        var kind = match.Groups["kind"];
        var otherKind = Kinds(match).All(word => word is "artifact" or "legendary artifact" or "colorless"
            or "Equipment" or "Spacecraft" or "Vehicle")
            ? "instant" : "artifact";
        if (count == 1 && line.Contains("that card is snow", StringComparison.Ordinal))
        {
            yield return line.Replace("that card is snow", "it's an artifact card", StringComparison.Ordinal);
            yield break;
        }
        var article = line[(kind.Index - 3)..kind.Index] == "an " ? 3 : 2;
        yield return line[..(kind.Index - article)] + "an " + otherKind + line[(kind.Index + kind.Length)..];
        if (count == 1) yield break;
        if (line.EndsWith("If you didn't put a card into your hand this way, draw a card", StringComparison.Ordinal))
            yield return line[..^"draw a card".Length] + "draw two cards";

        if (count > 2 && match.Groups["order"] is { Success: true } order)
            yield return Replace(order, order.Value == "any order" ? "a random order" : "any order");

        // The two printed forms pair a public prefix with the graveyard, and a private look with the bottom.
        var upper = char.IsUpper(match.Value[0]);
        var remainder = match.Value.Contains(". Then ", StringComparison.Ordinal) ? "Then put" : "Put";
        var quality = line[(kind.Index - article)..(kind.Index + kind.Length)];
        var countText = match.Groups["count"].Value;
        var publicPrefix = $"{(upper ? "Reveal" : "reveal")} the top {countText} cards of your library. You may put {quality} "
            + $"card from among them into your hand. {remainder} the rest into your graveyard";
        var privatePrefix = $"{(upper ? "Look" : "look")} at the top {countText} cards of your library. You may reveal {quality} "
            + $"card from among them and put it into your hand. {remainder} the rest on the bottom of your library in a random order";
        yield return line[..match.Index] + (match.Groups["order"].Success ? publicPrefix : privatePrefix)
            + line[(match.Index + match.Length)..];
    }

    private readonly TestGame _game;
    private readonly Player _you;
    private readonly ICard[] _prefix;
    private readonly ICard[] _eligible;
    private readonly ICard[] _outside;
    private readonly DecisionLog _decisions = new();
    private readonly List<CardRevealedEvent> _revealed;
    private readonly List<CardDrawnEvent> _drawn;
    private readonly bool _public;
    private readonly bool _chosenOrder;
    private readonly bool _decline;
    private readonly bool _singleCard;
    private readonly string _singleRest;
    private readonly bool _drawIfDeclined;
    private ICard[]? _atChoice;
    private int _checkedPrompts;

    internal TopTakeObserver(TestGame game, Player you, string words, bool decline = false, int? x = null)
    {
        _game = game;
        _you = you;
        _decline = decline;
        _drawIfDeclined = decline && words.EndsWith("If you didn't put a card into your hand this way, draw a card",
            StringComparison.Ordinal);
        var printed = Match(words);
        var kinds = Kinds(printed);
        var count = Count(printed, x);
        var stockCount = printed.Groups["count"].Value == "X" ? 3 : count;
        _public = printed.Groups["verb"].Value.Equals("reveal", StringComparison.OrdinalIgnoreCase);
        _chosenOrder = printed.Groups["order"].Value == "any order";
        _singleCard = printed.Groups["count"].Value.Length == 0;
        _singleRest = printed.Groups["rest"].Value;
        var names = Witnesses(words).Take(Math.Max(1, stockCount - 1)).ToArray();
        Assert.NotEmpty(names);
        var miss = kinds.Contains("legendary Turtle") ? "Horned Turtle"
            : kinds.Contains("historic") || kinds.Contains("Bat") ? "Grizzly Bears"
            : kinds.Any(kind => kind is "instant" or "sorcery" or "red" or "black") && !kinds.Contains("land") ? "Wastes"
            : "Opt";
        if (kinds.Contains("permanent") || kinds.Contains("blue")) miss = "Shock";
        var have = you.Zones.Library.CardsView.ToArray();
        var cards = Enumerable.Repeat(miss, stockCount - names.Length).Concat(names).Concat([names[0], names[0]])
            .Select(name => game.Place(you, name, ZoneType.Library)).ToArray();
        ((Zone)you.Zones.Library).ReorderLibraryTop([.. cards, .. have]);
        var library = cards.Concat(have).ToArray();
        _prefix = library.Take(count).ToArray();
        _eligible = cards.Skip(stockCount - names.Length).ToArray();
        _outside = library.Skip(count).ToArray();
        _decisions.Attach(game.Game);
        _revealed = game.Record<CardRevealedEvent>();
        _drawn = game.Record<CardDrawnEvent>();
    }

    internal int KeptCount => _prefix.Length != 0 && !_decline && _prefix.Intersect(_eligible).Any() ? 1 : 0;

    internal void Queue()
    {
        if (_prefix.Length == 0) return;
        if (_public) _game.Script(_you).QueueFromRevealed((_, offered) => Answer(offered));
        else _game.Script(_you).QueueLibraryPick(Answer);
        // A changed reading may ask for a bottom order where the printed one is random.
        // Give either question a legal answer and let Check enforce which questions were asked.
        if (_prefix.Length > 1)
            _game.Script(_you).QueueChoice(offered => offered.All(item => item is ICard)
                ? offered.Reverse().ToArray()
                : offered.Where(item => ReferenceEquals(item, _you)).ToArray());
        if (_decline && _singleRest.StartsWith("you may ", StringComparison.Ordinal))
            _game.Script(_you).QueueYesNo(true);

        ICard? Answer(IReadOnlyList<ICard> offered)
        {
            // A triggered look can wait until after the turn's draw. Keep the
            // arranged order and subtract the objects that actually drew.
            _atChoice ??= _prefix.Concat(_outside).Except(_drawn.Select(e => e.Card)).ToArray();
            return _decline ? null : offered.LastOrDefault();
        }
    }

    internal void Check(int times = 1)
    {
        var prompts = _decisions.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(prompt => prompt.For == _you && prompt.Context.Reason is DecisionReason.LookedAt or DecisionReason.FromRevealed)
            .ToArray();
        var alreadyChecked = _checkedPrompts;
        if (_prefix.Length == 0 && times == 1)
        {
            Assert.Empty(prompts);
            Assert.Empty(_revealed);
            Assert.Equal(_outside, _you.Zones.Library.CardsView);
            return;
        }
        Assert.Equal(times, prompts.Length - alreadyChecked);
        _checkedPrompts = prompts.Length;
        // An enters-or-attacks game checks each firing separately. Its later
        // firings use the library left by the first and check their zone deltas.
        if (times != 1 || alreadyChecked != 0) return;
        var prompt = Assert.Single(prompts);
        Assert.True(prompt.Optional);
        var library = Assert.IsType<ICard[]>(_atChoice);
        var prefix = library.Take(_prefix.Length).ToArray();
        var outside = library.Skip(_prefix.Length).ToArray();
        var eligible = prefix.Intersect(_eligible).ToArray();
        Assert.Equal(prefix, prompt.Shown);
        Assert.Equal(eligible, prompt.Options);
        var picked = _decline ? null : eligible.LastOrDefault();
        var reveals = _revealed.Where(e => e.Player == _you && e.From == ZoneType.Library && e.Viewers is null).ToArray();
        Assert.Equal(_public ? prefix : picked is null ? [] : [picked], reveals.Select(e => e.Card));
        Assert.All(reveals, reveal => Assert.Null(reveal.Viewers));
        Assert.DoesNotContain(_drawn, e => prefix.Contains(e.Card));
        if (_drawIfDeclined)
        {
            Assert.Contains(_drawn, draw => draw.Card == outside[0]);
            outside = outside[1..];
        }
        if (picked is not null) Assert.Equal(ZoneType.Hand, picked.Zone);
        var rest = prefix.Where(card => card != picked).ToArray();
        var orders = _decisions.Entries.Where(entry => entry.Decision.For == _you
            && entry.Decision.Context.Reason == DecisionReason.ReorderLibrary);
        if (_chosenOrder && rest.Length > 1) Assert.Single(orders);
        else Assert.Empty(orders);
        if (_singleCard && _prefix.Length == 1)
        {
            var expected = picked is not null ? outside : _singleRest switch
            {
                var text when text.EndsWith("graveyard", StringComparison.Ordinal) => outside,
                var text when text.EndsWith("library", StringComparison.Ordinal) => [.. outside, .. rest],
                _ => rest.Concat(outside).ToArray(),
            };
            Assert.Equal(expected, _you.Zones.Library.CardsView);
            return;
        }
        if (_public)
        {
            var restInPeace = _game.Players.Any(p => p.Zones.Battlefield.CardsView.Any(c => c.Name == ScenarioKit.GraveyardReplacement));
            Assert.All(rest, card => Assert.Equal(restInPeace ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
            Assert.Equal(outside, _you.Zones.Library.CardsView);
        }
        else
        {
            var after = _you.Zones.Library.CardsView;
            Assert.Equal(outside, after.Take(outside.Length));
            var bottom = after.Skip(outside.Length);
            if (_chosenOrder) Assert.Equal(rest.Reverse(), bottom);
            else Assert.Equal(rest.Select(card => card.InstanceId).Order(), bottom.Select(card => card.InstanceId).Order());
        }
    }
}
