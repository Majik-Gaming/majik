using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks the search's printed outcome using the printed characteristics of the cards offered as witnesses.</summary>
internal sealed partial class QualifiedLibrarySearchObserver
{
    [GeneratedRegex(@"^(?:(?:you may )?search your library|(?<each>each (?:player|opponent)) may search their library) for "
        + @"(?:an?|(?<any>any number of)|(?:up to )?(?<count>two|three|four|five|ten|X)) "
        + @"(?:(?<quality>[A-Za-z ,/-]+?) )?cards?(?:(?<join> or (?:an? )?| and/or )(?<alternate>[A-Za-z -]+?) cards?)?"
        + @"(?: with mana value (?<bound>X|[0-9]+)(?: or (?<comparison>less|greater|[0-9]+))?)?, "
        + @"(?<move>reveal |put |exile |then shuffle).+?\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

    [GeneratedRegex(@"^(?:you may )?search your library for (?:a card|any number of cards|up to (?:two|three) cards) named "
        + @"(?<name>.+?), (?<move>reveal |put ).+?, then shuffle\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    private static Match Words(string words) => Named().Match(words) is { Success: true } named ? named : Printed().Match(words);

    private static readonly Lazy<ImmutableArray<CardEntity>> Witnesses = new(() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => card.Layout == "normal")
            .OrderBy(card => card.OracleText?.Length ?? 0)
            .ThenBy(card => card.Name, StringComparer.Ordinal)]);

    private static readonly ImmutableArray<(string Word, string Symbol)> Colors =
        [("white", "W"), ("blue", "U"), ("black", "B"), ("red", "R"), ("green", "G")];

    private readonly int _count;
    private readonly string _witness;
    private readonly string _quality;
    private readonly ZoneType _destination;
    private readonly bool _tapped;
    private readonly string _each;
    private readonly string[] _names;
    private readonly bool _unbounded;
    private readonly bool _reveals;
    private readonly bool _onTop;
    private readonly bool _split;
    private readonly string _bound;
    private readonly string _comparison;
    private readonly int _announcedX;

    internal QualifiedLibrarySearchObserver(string words, int announcedX = 0)
    {
        var printed = Words(words);
        Assert.True(printed.Success, words);
        _quality = Quality(printed);
        _bound = printed.Groups["bound"].Value;
        _comparison = printed.Groups["comparison"].Value;
        _announcedX = announcedX;
        _each = printed.Groups["each"].Value;
        _names = Names(printed.Groups["name"].Value);
        _witness = _names.FirstOrDefault() ?? Witness(_quality, _bound, _comparison, announcedX)
            ?? throw new InvalidOperationException($"No witness has the qualities in '{words}'.");
        _unbounded = printed.Value.Contains("for any number of ", StringComparison.OrdinalIgnoreCase);
        _count = Found(printed);
        _onTop = words.Contains(" on top", StringComparison.OrdinalIgnoreCase);
        _split = words.Contains(" put one onto the battlefield tapped and the other into your hand", StringComparison.OrdinalIgnoreCase);
        _reveals = printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase);
        _destination = _onTop ? ZoneType.Library
            : _split ? ZoneType.Battlefield
            : words.Contains("into your hand", StringComparison.OrdinalIgnoreCase) || words.Contains("into their hand", StringComparison.OrdinalIgnoreCase)
                ? ZoneType.Hand
            : words.Contains(", exile ", StringComparison.OrdinalIgnoreCase) ? ZoneType.Exile
            : words.Contains("into your graveyard", StringComparison.OrdinalIgnoreCase) ? ZoneType.Graveyard : ZoneType.Battlefield;
        _tapped = words.Contains("battlefield tapped", StringComparison.OrdinalIgnoreCase);
    }

    private static int Found(Match printed)
    {
        if (printed.Value.Contains("for any number of ", StringComparison.OrdinalIgnoreCase)) return 2;
        if (printed.Value.Contains("for up to three cards named ", StringComparison.OrdinalIgnoreCase)) return 3;
        if (printed.Value.Contains("for up to two cards named ", StringComparison.OrdinalIgnoreCase)) return 2;
        return printed.Groups["count"].Value.ToUpperInvariant() switch
        {
            "TWO" => 2,
            "THREE" => 3,
            "FOUR" => 4,
            "FIVE" => 5,
            "TEN" => 10,
            "X" => BoardSpellGame.X,
            _ => 1,
        };
    }

    private static string[] Names(string printed) => printed.Length == 0 ? []
        : EmbeddedCardRepository.Shared.GetByName(printed) is not null ? [printed] : printed.Split(" or ");

    internal static bool Reads(string words) => (words.StartsWith("search your library for ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("each ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("you may search your library for ", StringComparison.OrdinalIgnoreCase))
        && Words(words) is { Success: true } printed
        && (printed.Value.EndsWith("then shuffle", StringComparison.OrdinalIgnoreCase)
            || printed.Value.EndsWith("then shuffle.", StringComparison.OrdinalIgnoreCase)
            || printed.Value.Contains("then shuffle and put ", StringComparison.OrdinalIgnoreCase)
            && (printed.Value.TrimEnd('.').EndsWith(" on top", StringComparison.OrdinalIgnoreCase)
                || printed.Value.TrimEnd('.').EndsWith(" on top in any order", StringComparison.OrdinalIgnoreCase)));

    internal static IEnumerable<string> LibraryWitnesses(string oracle, bool revealOnly = false)
    {
        foreach (var line in oracle.Split('\n'))
        {
            var start = line.IndexOf("search your library for ", StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var printed = Words(line[start..]);
            if (!Reads(line[start..]) || !printed.Success || revealOnly && !printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase))
                continue;
            var names = Names(printed.Groups["name"].Value);
            var witness = names.FirstOrDefault() ?? Witness(Quality(printed), printed.Groups["bound"].Value, printed.Groups["comparison"].Value);
            if (witness is null || names.Length > 0 && !CardImplementation.IsPlayable(witness, out _)) continue;
            yield return witness;
            for (var i = 1; i < Found(printed); i++) yield return witness;
        }
    }

    private static string Quality(Match printed) => printed.Groups["alternate"].Success
        ? $"{printed.Groups["quality"].Value} or {printed.Groups["alternate"].Value}" : printed.Groups["quality"].Value;

    private static string? Witness(string quality, string bound, string comparison, int announcedX = 0) =>
        Witnesses.Value.FirstOrDefault(card => Fits(card, quality) && Admits(card, bound, comparison, announcedX))?.Name;

    private static bool Admits(CardEntity card, string bound, string comparison, int announcedX)
    {
        if (bound.Length == 0) return true;
        var amount = bound is "X" or "x" ? announcedX : int.Parse(bound, System.Globalization.CultureInfo.InvariantCulture);
        var value = card.Cmc ?? 0;
        return comparison switch
        {
            "less" => value <= amount,
            "greater" => value >= amount,
            "" => value == amount,
            _ => value == amount || value == int.Parse(comparison, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    // "Instant or sorcery": either one.
    private static bool Fits(CardEntity card, string quality) =>
        quality.Length == 0 || quality.Split(" or ").Any(one => one.Split(' ').All(word => Describes(card, word)));

    /// <summary>Whether the named card has every printed quality the search asks for.</summary>
    internal bool Finds(string name) => _names.Length > 0 ? _names.Contains(name, StringComparer.Ordinal)
        : EmbeddedCardRepository.Shared.GetByName(name) is { } card && Fits(card, _quality) && Admits(card, _bound, _comparison, _announcedX);

    private static bool Describes(CardEntity card, string word)
    {
        if (word == "nonland") return !Describes(card, "land");
        if (word == "nonlegendary") return !Describes(card, "legendary");
        if (word == "colorless") return card.Colors is null or "" or "[]";
        foreach (var (name, symbol) in Colors)
            if (name == word) return card.Colors.Contains($"\"{symbol}\"", StringComparison.Ordinal);
        var words = card.TypeLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return word == "permanent"
            ? words.Any(type => type is "Land" or "Artifact" or "Enchantment" or "Creature" or "Planeswalker" or "Battle")
            : words.Contains(word, StringComparer.OrdinalIgnoreCase);
    }

    internal int Count => _count;
    internal bool FindsByName => _names.Length > 0;
    internal bool WitnessHasType(CardType type) => FindsByName && !CardImplementation.IsPlayable(_witness, out _)
        ? type == CardType.Creature
        : EmbeddedCardRepository.Shared.GetByName(_witness) is { } card && Describes(card, type.ToString());
    internal bool GoesToHand => _destination == ZoneType.Hand;
    internal bool Reveals => _reveals;
    // CR 701.19b: a search of a hidden zone for a stated quality may fail to find.
    internal bool HasStatedQuality => _quality.Length > 0 || _bound.Length > 0 || FindsByName;
    internal bool StaysInLibrary => _onTop;
    internal int CardsToHand(int found) => _split ? Math.Max(0, found - 1) : GoesToHand ? found : 0;

    // CR 101.4: who the words have search, in turn order.
    internal IEnumerable<Player> Searchers(TestGame game, Player you) => _each.Length == 0 ? [you]
        : _each.EndsWith("player", StringComparison.OrdinalIgnoreCase) ? game.Players
        : game.Players.Where(seat => seat != you);

    internal IReadOnlyList<ICard> Arrange(TestGame game, Player you, int resolutions = 4, bool queue = true) =>
        [.. Searchers(game, you).SelectMany(player => ArrangeOne(game, player, resolutions, queue)).ToArray()];

    private ICard[] ArrangeOne(TestGame game, Player player, int resolutions, bool queue)
    {
        if (queue && _each.Length > 0)
            for (var i = 0; i < resolutions; i++)
                game.Script(player).QueueYesNo(true);
        var witnesses = new ICard[_count * resolutions];
        for (var i = 0; i < witnesses.Length; i++)
            witnesses[i] = _names.Length > 0 && !CardImplementation.IsPlayable(_witness, out _)
                ? game.Place(player, DefinitionBuild.Build(CardDefinition.Creature(_witness, "", 2, 2).Build(), player), ZoneType.Library)
                : game.Place(player, _witness, ZoneType.Library);
        if (queue && _unbounded)
        {
            foreach (var batch in witnesses.Chunk(_count))
            {
                Queue(game, player, batch);
                if (batch[^1] != witnesses[^1]) game.Script(player).QueueLibraryPick(_ => null);
            }
        }
        else if (queue) Queue(game, player, witnesses);
        return witnesses;
    }

    internal static void Queue(TestGame game, Player player, IReadOnlyList<ICard> witnesses)
    {
        foreach (var witness in witnesses)
            game.Script(player).QueueLibraryPick(cards => cards.FirstOrDefault(card => card == witness));
    }

    internal Func<int, string> Observe(TestGame game, Player you, bool includesEarlierEvents = false)
    {
        var each = Searchers(game, you).Select(player => ObserveOne(game, player, includesEarlierEvents)).ToArray();
        return times => each.Select(observe => observe(times)).FirstOrDefault(seen => seen != "search resolved") ?? "search resolved";
    }

    private Func<int, string> ObserveOne(TestGame game, Player player, bool includesEarlierEvents)
    {
        var shuffles = 0;
        var arrived = 0;
        var shown = 0;
        var ordered = true;
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Player == player && e.Card.Name == _witness && e.From == ZoneType.Library && e.Viewers is null) shown++;
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ArrivedCard.Owner != player || e.ArrivedCard.Name != _witness || e.FromZone != ZoneType.Library) return;
            // CR 614.6: Rest in Peace makes the library card arrive in exile instead of the graveyard.
            var destination = _destination == ZoneType.Graveyard && game.Players.Any(seat =>
                seat.Zones.Battlefield.CardsView.Any(card => card.Name == ScenarioKit.GraveyardReplacement))
                ? ZoneType.Exile : _destination;
            if (_split && arrived % _count > 0) destination = ZoneType.Hand;
            if (e.ToZone != destination) return;
            if (_reveals) ordered &= shown > arrived;
            if (destination == ZoneType.Battlefield) ordered &= e.ArrivedCard is Permanent permanent && permanent.IsTapped == EntersTapped(game, player, permanent);
            arrived++;
        });
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player != player) return;
            shuffles++;
            if (_onTop)
            {
                var atTop = player.Zones.Library.CardsView.Take(_count).Count(card => card.Name == _witness);
                ordered &= atTop == _count && (!_reveals || shown == shuffles * _count);
                arrived += atTop;
            }
            ordered &= arrived == shuffles * _count;
        });

        return times =>
        {
            if (includesEarlierEvents) times = Math.Max(times, shuffles);
            var expectedShown = _reveals ? times * _count : 0;
            return shuffles == times && arrived == times * _count && shown == expectedShown && ordered
                ? "search resolved" : $"{shuffles} shuffles, {arrived} arrivals, {shown} reveals, in order: {ordered}";
        };
    }

    private bool EntersTapped(TestGame game, Player player, Permanent card) =>
        _tapped || (card.HasType(CardType.Creature) || card.HasType(CardType.Land) && !card.HasSupertype(CardSupertype.Basic))
        && game.Players.Any(other => other != player && other.Zones.Battlefield.CardsView
            .Any(permanent => permanent.Name == "Thalia, Heretic Cathar" && permanent is Permanent { IsPresentOnBattlefield: true }));

    internal Action<int> Watch(TestGame game, Player player, bool includesEarlierEvents = false)
    {
        var observe = Observe(game, player, includesEarlierEvents);
        return times => Assert.Equal("search resolved", observe(times));
    }

}
