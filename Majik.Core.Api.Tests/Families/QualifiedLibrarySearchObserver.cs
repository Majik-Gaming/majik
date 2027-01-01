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
        + @"(?:an? |(?<several>up to (?<most>two|three) ))(?:(?<quality>[A-Za-z -]+?) )?cards?(?: or (?:an? )?[A-Za-z -]+? card)?"
        + @"(?: with mana value (?<bound>X|[0-9]+) or less)?, (?<move>reveal |put ).+?, then shuffle\.?$", RegexOptions.IgnoreCase)]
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

    internal QualifiedLibrarySearchObserver(string words)
    {
        var printed = Words(words);
        Assert.True(printed.Success, words);
        _quality = printed.Groups["quality"].Value;
        _each = printed.Groups["each"].Value;
        _names = Names(printed.Groups["name"].Value);
        _witness = _names.FirstOrDefault() ?? Witness(_quality, printed.Groups["bound"].Value)
            ?? throw new InvalidOperationException($"No witness has the qualities in '{words}'.");
        _unbounded = printed.Value.Contains("for any number of cards named ", StringComparison.OrdinalIgnoreCase);
        _count = Found(printed);
        _destination = printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase)
            ? ZoneType.Hand : words.Contains("into your graveyard", StringComparison.OrdinalIgnoreCase)
                ? ZoneType.Graveyard : ZoneType.Battlefield;
        _tapped = words.Contains("battlefield tapped", StringComparison.OrdinalIgnoreCase);
    }

    private static int Found(Match printed)
    {
        if (printed.Value.Contains("for any number of cards named ", StringComparison.OrdinalIgnoreCase)) return 2;
        if (printed.Value.Contains("for up to three cards named ", StringComparison.OrdinalIgnoreCase)) return 3;
        if (printed.Value.Contains("for up to two cards named ", StringComparison.OrdinalIgnoreCase)) return 2;
        return printed.Groups["most"].Value.ToUpperInvariant() switch
        {
            "TWO" => 2,
            "THREE" => 3,
            _ => 1,
        };
    }

    private static string[] Names(string printed) => printed.Length == 0 ? []
        : EmbeddedCardRepository.Shared.GetByName(printed) is not null ? [printed] : printed.Split(" or ");

    internal static bool Reads(string words) => (words.StartsWith("search your library for ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("each ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith("you may search your library for ", StringComparison.OrdinalIgnoreCase))
        && Words(words).Success;

    internal static IEnumerable<string> LibraryWitnesses(string oracle, bool revealOnly = false)
    {
        foreach (var line in oracle.Split('\n'))
        {
            var start = line.IndexOf("search your library for ", StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var printed = Words(line[start..]);
            if (!printed.Success || revealOnly && !printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase))
                continue;
            var names = Names(printed.Groups["name"].Value);
            var witness = names.FirstOrDefault() ?? Witness(printed.Groups["quality"].Value, printed.Groups["bound"].Value);
            if (witness is null || names.Length > 0 && !CardImplementation.IsPlayable(witness, out _)) continue;
            yield return witness;
            for (var i = 1; i < Found(printed); i++) yield return witness;
        }
    }

    // Under X the witness costs nothing, so it fits whatever a game announces.
    private static string? Witness(string quality, string bound) => Witnesses.Value.FirstOrDefault(card => Fits(card, quality)
        && (bound.Length == 0 || (card.Cmc ?? 0) <= (bound is "X" or "x" ? 0 : int.Parse(bound, System.Globalization.CultureInfo.InvariantCulture))))?.Name;

    // "Instant or sorcery": either one.
    private static bool Fits(CardEntity card, string quality) =>
        quality.Length == 0 || quality.Split(" or ").Any(one => one.Split(' ').All(word => Describes(card, word)));

    /// <summary>Whether the named card has every printed quality the search asks for.</summary>
    internal bool Finds(string name) => _names.Length > 0 ? _names.Contains(name, StringComparer.Ordinal)
        : Fits(EmbeddedCardRepository.Shared.GetByName(name)!, _quality);

    private static bool Describes(CardEntity card, string word)
    {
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
    internal bool GoesToHand => _destination == ZoneType.Hand;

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
            if (e.ToZone != destination) return;
            if (_destination == ZoneType.Hand) ordered &= shown > arrived;
            else if (_destination == ZoneType.Battlefield) ordered &= e.ArrivedCard is Permanent permanent && permanent.IsTapped == EntersTapped(game, player, permanent);
            arrived++;
        });
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player == player) ordered &= arrived == ++shuffles * _count;
        });

        return times =>
        {
            if (includesEarlierEvents) times = Math.Max(times, shuffles);
            var expectedShown = GoesToHand ? times * _count : 0;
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
