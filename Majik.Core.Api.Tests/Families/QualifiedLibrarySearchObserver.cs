using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks the search's printed outcome using the printed characteristics of the cards offered as witnesses.</summary>
internal sealed partial class QualifiedLibrarySearchObserver
{
    [GeneratedRegex(@"^(?:you may )?search your library for (?:an? |(?<several>up to two ))(?<quality>[A-Za-z -]+?) cards?, (?<move>reveal |put ).+?, then shuffle\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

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

    internal QualifiedLibrarySearchObserver(string words)
    {
        var printed = Printed().Match(words);
        Assert.True(printed.Success, words);
        _quality = printed.Groups["quality"].Value;
        _witness = Witness(_quality)
            ?? throw new InvalidOperationException($"No witness has the qualities in '{words}'.");
        _count = printed.Groups["several"].Success ? 2 : 1;
        _destination = printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase)
            ? ZoneType.Hand : ZoneType.Battlefield;
        _tapped = words.Contains("battlefield tapped", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Reads(string words) => words.StartsWith("search your library for ", StringComparison.OrdinalIgnoreCase)
        && Printed().IsMatch(words);

    internal static IEnumerable<string> LibraryWitnesses(string oracle, bool revealOnly = false)
    {
        foreach (var line in oracle.Split('\n'))
        {
            var start = line.IndexOf("search your library for ", StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var printed = Printed().Match(line[start..]);
            if (!printed.Success || revealOnly && !printed.Groups["move"].Value.Equals("reveal ", StringComparison.OrdinalIgnoreCase)
                || Witness(printed.Groups["quality"].Value) is not { } witness) continue;
            yield return witness;
            if (printed.Groups["several"].Success) yield return witness;
        }
    }

    private static string? Witness(string quality) => Witnesses.Value.FirstOrDefault(card => Fits(card, quality))?.Name;

    // "Instant or sorcery": either one.
    private static bool Fits(CardEntity card, string quality) =>
        quality.Split(" or ").Any(one => one.Split(' ').All(word => Describes(card, word)));

    /// <summary>Whether the named card has every printed quality the search asks for.</summary>
    internal bool Finds(string name) => Fits(EmbeddedCardRepository.Shared.GetByName(name)!, _quality);

    private static bool Describes(CardEntity card, string word)
    {
        foreach (var (name, symbol) in Colors)
            if (name == word) return card.Colors.Contains($"\"{symbol}\"", StringComparison.Ordinal);
        var words = card.TypeLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return word == "permanent"
            ? words.Any(type => type is "Land" or "Artifact" or "Enchantment" or "Creature" or "Planeswalker" or "Battle")
            : words.Contains(word, StringComparer.OrdinalIgnoreCase);
    }

    internal int Count => _count;
    internal bool GoesToHand => _destination == ZoneType.Hand;

    internal IReadOnlyList<ICard> Arrange(TestGame game, Player player, int resolutions = 4, bool queue = true)
    {
        var witnesses = new ICard[_count * resolutions];
        for (var i = 0; i < witnesses.Length; i++)
            witnesses[i] = game.Place(player, _witness, ZoneType.Library);
        if (queue) Queue(game, player, witnesses);
        return witnesses;
    }

    internal static void Queue(TestGame game, Player player, IReadOnlyList<ICard> witnesses)
    {
        foreach (var witness in witnesses)
            game.Script(player).QueueLibraryPick(cards => cards.FirstOrDefault(card => card == witness));
    }

    internal Func<int, string> Observe(TestGame game, Player player, bool includesEarlierEvents = false)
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
            if (e.ArrivedCard.Owner != player || e.ArrivedCard.Name != _witness
                || e.FromZone != ZoneType.Library || e.ToZone != _destination) return;
            if (_destination == ZoneType.Hand) ordered &= shown > arrived;
            else ordered &= e.ArrivedCard is Permanent permanent && permanent.IsTapped == EntersTapped(game, player, permanent);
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
