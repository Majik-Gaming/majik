using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class LookAssignmentsObserver
{
    private readonly TestGame _game;
    private readonly Player _you;
    private readonly string _words;
    private readonly DecisionLog _questions = new();
    private readonly List<CardRevealedEvent> _reveals;
    private readonly List<CardMovedEvent> _moves;
    private readonly ICard[] _prefix;
    private readonly ICard[] _outside;
    private readonly ICard[] _eligible;
    private readonly ICard[] _kept;
    private readonly ICard[] _remainder;
    private readonly bool _bottom;
    private readonly bool _chosen;
    private readonly bool _public;
    private readonly bool _upTo;
    private readonly bool _filtered;
    private readonly int _keep;
    private readonly PrintedTake? _many;
    private readonly TopBattlefieldObserver? _entry;

    [GeneratedRegex(@"(?:look at|reveal) (?:the top (?<count>\w+) cards of your library|(?<count>twice X|that many) cards from the top of your library)", RegexOptions.IgnoreCase)]
    private static partial Regex Look();

    [GeneratedRegex(@"\bput (?<up>up to )?(?<keep>one|two|three|four|five|six|seven|eight|nine|ten|X)(?: of them| of those cards| cards from among them)? into your hand", RegexOptions.IgnoreCase)]
    private static partial Regex Picks();

    internal static bool Reads(string words) => TopBattlefieldObserver.Reads(words) || Look().IsMatch(words) && words.Contains(" into your hand", StringComparison.Ordinal)
        && (Picks().IsMatch(words) || words.Contains(" card from among them", StringComparison.Ordinal)
            || TypedPicks().IsMatch(words) || words.Contains(" cards of the chosen type revealed this way", StringComparison.Ordinal))
        && !TopTakeObserver.Reads(words);

    internal static IEnumerable<string> Mutations(string words)
    {
        var count = Look().Match(words).Groups["count"];
        var other = count.Value == "two" ? "three" : "two";
        if (!words.Contains("where X is", StringComparison.Ordinal) && count.Success
            && !words.Contains(" and the other ", StringComparison.Ordinal))
            yield return words[..count.Index] + other + words[(count.Index + count.Length)..];
        if (words.Contains("in a random order", StringComparison.Ordinal) && (TopBattlefieldObserver.Reads(words) || PrintedTake.Of(words) is not null))
            yield return words.Replace("in a random order", "in any order", StringComparison.Ordinal);
        yield return words.TrimEnd('.') + ". Shuffle.";
    }

    internal static void Stock(TestGame game, Player you, string words)
    {
        if (TopBattlefieldObserver.Reads(words))
        {
            TopBattlefieldObserver.Stock(game, you, words);
            return;
        }
        if (words.Contains("artifacts you control", StringComparison.Ordinal))
            for (var i = 0; i < 3; i++) game.Place(you, "Memnite");
        if (words.Contains("creatures you control", StringComparison.Ordinal))
            for (var i = 0; i < 3; i++) game.Place(you, "Grizzly Bears");
        if (words.Contains("lands you control", StringComparison.Ordinal))
            foreach (var land in new[] { "Forest", "Mountain", "Island" }) game.Place(you, land);
        if (words.Contains("Forests you control", StringComparison.Ordinal))
            for (var i = 0; i < 3; i++) game.Place(you, "Forest");

        var library = (Zone)you.Zones.Library;
        var others = library.CardsView.ToArray();
        if (PrintedTake.Of(words) is { } many)
        {
            library.ReorderLibraryTop([.. many.Stock(game, you, words), .. others]);
            return;
        }
        var stock = new[] { "Opt", "Forest", "Grizzly Bears", "Shock", "Plains", "Hill Giant", "Island", "Memnite" };
        var cards = Enumerable.Range(0, 4).SelectMany(_ => stock)
            .Select(name => game.Place(you, name, ZoneType.Library)).ToArray();
        library.ReorderLibraryTop([.. cards, .. others]);
    }

    internal LookAssignmentsObserver(TestGame game, Player you, string words, int x = BoardSpellGame.X, int? count = null)
    {
        _game = game;
        _you = you;
        _words = words;
        _questions.Attach(game.Game);
        _reveals = game.Record<CardRevealedEvent>();
        _moves = game.Record<CardMovedEvent>();
        if (TopBattlefieldObserver.Reads(words))
        {
            _entry = new(game, you, words.TrimEnd('.'), x, count, _questions, _reveals, _moves);
            _prefix = _outside = _eligible = _kept = _remainder = [];
            return;
        }
        _bottom = words.Contains(" on the bottom of your library", StringComparison.Ordinal);
        _chosen = words.Contains(" in any order", StringComparison.Ordinal);
        _many = PrintedTake.Of(words);
        _public = words.StartsWith("reveal ", StringComparison.OrdinalIgnoreCase) || _many?.Prechoice is not null;
        _filtered = _public || words.Contains("You may reveal ", StringComparison.Ordinal);
        var picks = Picks().Match(words);
        _upTo = _many?.Optional ?? (picks.Groups["up"].Success || !_public && _filtered);
        var all = you.Zones.Library.CardsView.ToArray();
        var looked = count ?? Count(you, words, x);
        _keep = _many is { } many ? many.All || many.Any ? looked : many.Slots ? many.Kinds.Length : many.Cap ?? 1
            : picks.Success ? Number(picks.Groups["keep"].Value, x) : 1;
        _prefix = all.Take(looked).ToArray();
        _outside = all.Skip(looked).ToArray();
        _eligible = _many is { } printed ? _prefix.Where(printed.Qualifies).ToArray()
            : _filtered ? _prefix.Where(card => card.HasType(CardType.Creature)
                || words.Contains("creature or land", StringComparison.Ordinal) && card.HasType(CardType.Land)).ToArray() : _prefix;
        _kept = _many?.Select(_eligible, _keep) ?? _eligible.TakeLast(_keep).ToArray();
        _remainder = _prefix.Except(_kept).ToArray();
    }

    internal int CardsToHand => _entry?.CardsToHand ?? _kept.Length;

    internal void Queue()
    {
        if (_entry is not null)
        {
            _entry.Queue();
            return;
        }
        var script = _game.Script(_you);
        if (_many?.Prechoice is { } want) script.QueueChoice(offered => [offered.Single(option => Equals(option, want))]);
        if (_many?.All == true || _many is not null && _eligible.Length == 0)
        {
            // The mandatory set, or an empty eligible set, never asks which cards to take.
        }
        else if (_public && _keep == 1)
        {
            if (_upTo || _eligible.Length > 1) script.QueueFromRevealed((_, offered) => offered.LastOrDefault());
        }
        else if (_keep == 1 && (_upTo || _eligible.Length > 1)) script.QueueLibraryPick(offered => offered.LastOrDefault());
        var prior = script.OtherDeclarativeChoice;
        script.OtherDeclarativeChoice = request =>
        {
            if (request is { Kind: ChoiceKind.PickN, Shown: { } shown, Candidates: { } offered }
                && shown.Any(card => _prefix.Contains(card) || _many is null && _outside.Contains(card)))
                return _many is null ? offered.TakeLast(request.Max).ToArray()
                    : offered.OfType<ICard>().Where(_kept.Contains).Take(request.Max).ToArray();
            if (_chosen && request is { Kind: ChoiceKind.Order, Candidates: { } cards }
                && request.Intent.HasAny(BotIntent.LibraryReorder) && cards.OfType<ICard>().All(_prefix.Contains))
                return cards.Reverse().ToArray();
            return prior?.Invoke(request);
        };
    }

    internal void Check(int times = 1)
    {
        if (_entry is not null)
        {
            _entry.Check(times);
            return;
        }
        var decisions = _questions.Entries.Select(entry => entry.Decision)
            .Where(decision => decision.For == _you && decision.Context.Reason is DecisionReason.LookedAt or DecisionReason.FromRevealed)
            .ToArray();
        if (times == 0)
        {
            Assert.Empty(decisions);
            Assert.DoesNotContain(_moves, move => move.FromZone == ZoneType.Library && _prefix.Contains(move.ArrivedCard));
            return;
        }

        if (_many?.All == true || _keep == 0 || !_upTo && _eligible.Length <= _keep
            || _eligible.Length == 0 && (!_filtered || _many is not null))
            Assert.Empty(decisions);
        else if (_keep == 1)
        {
            var decision = Assert.IsType<ChooseOne<ICard>>(Assert.Single(decisions));
            Assert.Equal(_prefix, decision.Shown);
            Assert.Equal(_eligible, decision.Options);
            Assert.Equal(_upTo, decision.Optional);
        }
        else
        {
            var decision = Assert.IsType<ChooseSome<ICard>>(Assert.Single(decisions));
            Assert.Equal(_eligible, decision.Options);
            Assert.Equal(_upTo ? 0 : _keep, decision.AtLeast);
            Assert.Equal(_many?.Slots == true ? _kept.Length : Math.Min(_keep, _eligible.Length), decision.AtMost);
            if (_many is not null) Assert.Equal(_prefix, decision.Shown);
        }

        Assert.All(_kept, card => Assert.Equal(ZoneType.Hand, card.Zone));
        var destination = _words.EndsWith("exile the rest", StringComparison.Ordinal) ? ZoneType.Exile
            : _bottom ? ZoneType.Library : ZoneType.Graveyard;
        if (destination == ZoneType.Graveyard && _game.Players.Any(player => player.Zones.Battlefield.CardsView.Any(card => card.Name == ScenarioKit.GraveyardReplacement)))
            destination = ZoneType.Exile;
        Assert.All(_remainder, card => Assert.Equal(destination, card.Zone));
        Assert.Equal(_outside, _you.Zones.Library.CardsView.Take(_outside.Length));
        if (_bottom && _chosen)
        {
            Assert.Equal(_remainder.Reverse(), _you.Zones.Library.CardsView.Skip(_outside.Length));
            var order = _questions.Entries.Select(entry => entry.Decision).OfType<ChooseOrder<ICard>>()
                .Where(decision => decision.For == _you && decision.Context.Reason == DecisionReason.ReorderLibrary);
            if (_remainder.Length > 1) Assert.Equal(_remainder, Assert.Single(order).Items);
            else if (_many is not null) Assert.Empty(order);
        }
        if (_bottom && !_chosen)
        {
            Assert.DoesNotContain(_questions.Entries, entry => entry.Decision is ChooseOrder<ICard> order
                && order.For == _you && order.Context.Reason == DecisionReason.ReorderLibrary);
            Assert.Equal(_remainder.Select(card => card.InstanceId).Order(),
                _you.Zones.Library.CardsView.Skip(_outside.Length).Select(card => card.InstanceId).Order());
        }
        var revealed = _reveals.Where(reveal => reveal.Player == _you && reveal.From == ZoneType.Library && reveal.Viewers is null);
        Assert.Equal(_public ? _prefix : _filtered ? _kept : [], revealed.Select(reveal => reveal.Card));
    }

    internal void CheckRepeatedGraveyardLook(int times)
    {
        var decisions = _questions.Entries.Select(entry => entry.Decision)
            .OfType<ChooseSome<ICard>>().Where(decision =>
                decision.For == _you && decision.Context.Reason == DecisionReason.LookedAt).ToArray();
        Assert.Equal(times, decisions.Length);
        var original = _prefix.Concat(_outside).ToArray();
        for (var i = 0; i < times; i++)
        {
            var offer = original.Skip(i * _prefix.Length).Take(_prefix.Length).ToArray();
            Assert.Equal(offer, decisions[i].Options);
            Assert.Equal(_keep, decisions[i].AtLeast);
            Assert.Equal(_keep, decisions[i].AtMost);
            Assert.All(offer.TakeLast(_keep), card => Assert.Equal(ZoneType.Hand, card.Zone));
            Assert.All(offer.SkipLast(_keep), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        }
        Assert.Equal(original.Skip(times * _prefix.Length), _you.Zones.Library.CardsView);
    }

    private static int Count(Player you, string words, int x) =>
        words.Contains("amount of mana spent", StringComparison.Ordinal) ? x
        : words.Contains("basic land types", StringComparison.Ordinal) ? Lands(you, null).SelectMany(card => card.Subtypes).Distinct().Count()
        : words.Contains("twice the number of lands", StringComparison.Ordinal) ? 2 * Lands(you, null).Count()
        : words.Contains("lands you control", StringComparison.Ordinal) ? Lands(you, null).Count()
        : words.Contains("Forests you control", StringComparison.Ordinal) ? Lands(you, CardSubtype.Forest).Count()
        : words.Contains("artifacts you control", StringComparison.Ordinal) ? CountType(you, CardType.Artifact)
        : words.Contains("creatures you control", StringComparison.Ordinal) ? CountType(you, CardType.Creature)
        : Number(Look().Match(words).Groups["count"].Value, x);

    private static int CountType(Player you, CardType type) =>
        you.Zones.Battlefield.CardsView.Count(card => card.HasType(type));

    private static int Number(string word, int x) => word switch
    {
        "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7,
        "eight" => 8, "nine" => 9, "ten" => 10, "X" or "that many" => x, "twice X" => 2 * x,
        _ => throw new ArgumentException($"No count for '{word}'.", nameof(word)),
    };

    private static IEnumerable<ICard> Lands(Player you, CardSubtype? subtype) =>
        you.Zones.Battlefield.CardsView.Where(card => card.HasType(CardType.Land)
            && (subtype is null || card.Subtypes.Contains(subtype.Value)));
}
