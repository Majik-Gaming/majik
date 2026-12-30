using System.Text.RegularExpressions;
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
    [GeneratedRegex(@"\b(?<verb>[Ll]ook at|[Rr]eveal) the top (?<count>\w+) cards of your library\. You may (?:reveal|put) an? (?<kind>[^.]+?) card from among them(?: and put (?:it|that card))? into your hand\. (?:Then )?(?:[Pp]ut the rest on the bottom of your library in (?<order>any order|a random order)|[Pp]ut the rest into your graveyard)\b")]
    private static partial Regex Printed();

    internal static Match Match(string words) => Printed().Match(words);
    internal static bool Reads(string words) => Match(words) is { Success: true } read && read.Length == words.TrimEnd('.').Length;
    internal static string[] Witnesses(string words) => [.. Kinds(Match(words)).Select(Witness)];
    private static string[] Kinds(Match printed) => printed.Groups["kind"].Value.Split([", or ", ", ", " or "], StringSplitOptions.None);

    private static string Witness(string kind) => kind switch
    {
        "artifact" or "historic" or "colorless" => "Memnite",
        "permanent" or "creature" or "green" => "Grizzly Bears",
        "enchantment" or "Aura" => "Pacifism",
        "land" or "Forest" => "Forest",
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
        "Hero" => "Captain America, First Avenger",
        "Mutant" => "Donatello, Gadget Master", "Ninja" => "Ninja of the Deep Hours",
        "Turtle" => "Horned Turtle", "legendary Turtle" => "Archelos, Lagoon Mystic",
        "Bat" => "Gloomhunter", "Bird" => "Storm Crow", "Mouse" => "Heartfire Hero", "Rabbit" => "Vizzerdrix",
        "Ally" => "Hada Freeblade", "Lesson" => "Environmental Sciences", "Saga" => "The Birth of Meletis",
        "Shrine" => "Honden of Infinite Rage", "Tyvar" => "Tyvar Kell", "planeswalker" => "Garruk Wildspeaker",
        "Knight" => "White Knight", "legendary creature" => "Isamaru, Hound of Konda",
        "legendary artifact" => "Spear of Heliod", "Human creature" => "Elite Vanguard",
        "basic Plains" => "Plains", "Spacecraft" => "Atmospheric Greenhouse",
        _ => throw new ArgumentException($"Missing witness for {kind}."),
    };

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

    internal TopTakeObserver(TestGame game, Player you, string words, bool decline = false)
    {
        _game = game;
        _you = you;
        _decline = decline;
        var printed = Match(words);
        var kinds = Kinds(printed);
        var count = printed.Groups["count"].Value switch
        {
            "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8,
            "nine" => 9, "ten" => 10, _ => throw new ArgumentException($"Missing count in {words}."),
        };
        _public = printed.Groups["verb"].Value.Equals("reveal", StringComparison.OrdinalIgnoreCase);
        _chosenOrder = printed.Groups["order"].Value == "any order";
        var names = kinds.Take(count - 1).Select(Witness).ToArray();
        var miss = kinds.Contains("legendary Turtle") ? "Horned Turtle"
            : kinds.Any(kind => kind is "instant" or "sorcery" or "red" or "black") && !kinds.Contains("land") ? "Wastes"
            : "Opt";
        if (kinds.Contains("permanent") || kinds.Contains("blue")) miss = "Shock";
        var have = you.Zones.Library.CardsView.ToArray();
        var cards = Enumerable.Repeat(miss, count - names.Length).Concat(names).Append(names[0])
            .Select(name => game.Place(you, name, ZoneType.Library)).ToArray();
        ((Zone)you.Zones.Library).ReorderLibraryTop([.. cards, .. have]);
        _prefix = cards[..count];
        _eligible = _prefix.TakeLast(names.Length).ToArray();
        _outside = [cards[^1], .. have];
        _decisions.Attach(game.Game);
        _revealed = game.Record<CardRevealedEvent>();
        _drawn = game.Record<CardDrawnEvent>();
    }

    internal void Queue()
    {
        if (_public) _game.Script(_you).QueueFromRevealed((_, offered) => _decline ? null : offered.LastOrDefault());
        else _game.Script(_you).QueueLibraryPick(offered => _decline ? null : offered.LastOrDefault());
        if (_chosenOrder) _game.Script(_you).QueueChoice(cards => cards.Reverse().ToArray());
    }

    internal void Check(int times = 1)
    {
        var prompts = _decisions.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(prompt => prompt.For == _you && prompt.Context.Reason is DecisionReason.LookedAt or DecisionReason.FromRevealed)
            .ToArray();
        Assert.Equal(times, prompts.Length);
        if (times != 1) return;
        var prompt = Assert.Single(prompts);
        Assert.True(prompt.Optional);
        Assert.Equal(_prefix, prompt.Shown);
        Assert.Equal(_eligible, prompt.Options);
        var picked = _decline ? null : _eligible[^1];
        Assert.Equal(_public ? _prefix : picked is null ? [] : [picked],
            _revealed.Where(e => e.Player == _you && e.From == ZoneType.Library).Select(e => e.Card));
        Assert.DoesNotContain(_drawn, e => _prefix.Contains(e.Card));
        if (picked is not null) Assert.Equal(ZoneType.Hand, picked.Zone);
        var rest = _prefix.Where(card => card != picked).ToArray();
        if (_public)
        {
            var restInPeace = _game.Players.Any(p => p.Zones.Battlefield.CardsView.Any(c => c.Name == ScenarioKit.GraveyardReplacement));
            Assert.All(rest, card => Assert.Equal(restInPeace ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
            Assert.Equal(_outside, _you.Zones.Library.CardsView);
        }
        else
        {
            var after = _you.Zones.Library.CardsView;
            Assert.Equal(_outside, after.Take(_outside.Length));
            var bottom = after.Skip(_outside.Length);
            if (_chosenOrder) Assert.Equal(rest.Reverse(), bottom);
            else Assert.Equal(rest.Select(card => card.InstanceId).Order(), bottom.Select(card => card.InstanceId).Order());
        }
    }
}
