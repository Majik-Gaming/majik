using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Predicts the events of the printed instructions without inspecting their engine definitions.</summary>
internal sealed partial class JoinedInstructionObservation
{
    private const string NextClause = @"(?=(?:(?:you|each (?:other )?(?:player|opponent)|that (?:player|opponent)|target (?:player|opponent)) |(?:draw|gain|lose|discard|mill)s? |target |create |put |scry |surveil |it deals |investigate\b))";

    [GeneratedRegex(@", then |\. Then |\. |, and | and " + NextClause)]
    private static partial Regex Joints();

    [GeneratedRegex(@", then |\. Then |\. |, and |(?:, | and )" + NextClause)]
    private static partial Regex DiscardJoints();

    [GeneratedRegex(@"^(?:(you|each (?:other )?player|each opponent|target player|target opponent|that player|that opponent) )?(draws?|discards?|mills?|gains?|loses?|scry|surveil) (a|one|two|three|four|five|seven|[0-9]+|their hand|your hand)(?: cards?| life)?(?: at random)?$")]
    private static partial Regex PlayerInstruction();

    [GeneratedRegex(@"^.+ deals ([0-9]+) damage to (each opponent|you|target opponent|target player(?: or planeswalker)?|any target)$")]
    private static partial Regex Damage();

    [GeneratedRegex(@"^.+ deals ([0-9]+) damage to each creature$")]
    private static partial Regex Sweep();

    [GeneratedRegex(@"^put (a|two|three) (.+?) counters? on (.+)$")]
    private static partial Regex Counters();

    [GeneratedRegex(@"^if it has (\w+) or more (\w+) counters on it, draw (a|two) cards?$")]
    private static partial Regex CounterThreshold();

    [GeneratedRegex(@"^(?:you )?create (a|two|three) (Treasure|Food|Clue) tokens?$")]
    private static partial Regex ResourceToken();

    [GeneratedRegex(@"^put (a|two) cards? from your hand on top of your library(?: in any order)?$")]
    private static partial Regex HandToTop();

    private sealed record Part(string Kind, int Count, string Who = "", string Detail = "", TokenWords? Token = null);
    private sealed record Trace(string Kind, object? Who, int Amount, string Detail = "");

    private readonly Part[] _parts;
    private JoinedInstructionObservation(Part[] parts) => _parts = parts;
    internal bool Discards => _parts.Any(part => part.Kind == "discard");

    internal bool TargetsPlayer => _parts.Any(part => part.Who is "target player" or "target player or planeswalker" or "target opponent" or "any target");
    internal bool TargetsCreature => _parts.Any(part => part.Who.Contains("target creature", StringComparison.Ordinal));
    internal string? GraveyardTarget => _parts.FirstOrDefault(part => part.Kind is "bury-one" or "exile")?.Detail;
    internal bool TargetsLand => _parts.Any(part => part.Who == "target land");
    internal int Draws => _parts.Where(part => part.Kind == "draw" && part.Who is "" or "you").Sum(part => part.Count);
    internal bool DrawsForOtherPlayers => _parts.Any(part => part.Kind == "draw" && part.Who is not ("" or "you"));
    internal int Gains => _parts.Where(part => part.Kind == "gain").Sum(part => part.Count);
    internal bool ReducesLife => _parts.Any(part => part.Kind is "lose" or "damage");
    internal bool ControllerOnly => _parts.All(part => part.Who is "" or "you"
        && part.Kind is "draw" or "discard" or "lose" or "scry" or "surveil");
    internal bool AddsTargetCreatureCountersThenCreatesTokens => _parts is
        [{ Kind: "counter", Who: "target creature" }, { Kind: "token" }];
    internal bool AddsSourceCountersThenDamagesOpponents => _parts is
        [{ Kind: "counter", Who: "~" or "this creature" }, { Kind: "damage", Who: "each opponent" }];
    internal bool SeatChangesOnly => _parts.All(part => part.Kind is "draw" or "gain" or "lose" or "damage" or "scry" or "surveil");
    internal bool SeatChangesWithPredefinedTokens => _parts.All(part => part.Kind is "gain" or "lose" or "damage"
        || part is { Kind: "token", Token: null });
    internal bool WatchesOrderedHitSteps => _parts.All(part => part.Kind is "draw" or "counter" or "threshold-draw"
        or "scry" or "token" or "destroy") && _parts.All(part => part.Kind == "threshold-draw" || part.Who is "" or "you" or "~" or "this creature" or "that creature");
    internal bool DestroysDealer => _parts.Any(part => part is { Kind: "destroy", Who: "that creature" });
    internal bool ChecksCounterThreshold => _parts.Any(part => part.Kind == "threshold-draw");
    internal bool CreatesTokens => _parts.Any(part => part.Kind == "token");
    private bool Populates => _parts.Any(part => part.Kind == "populate");
    internal IReadOnlyList<string> Looks => _parts.Where(part => part.Kind is "scry" or "surveil")
        .Select(part => $"{part.Kind} {part.Count.ToString(CultureInfo.InvariantCulture)}").ToArray();

    internal static JoinedInstructionObservation? Read(string words)
    {
        var splitter = words.Contains("discard", StringComparison.OrdinalIgnoreCase) ? DiscardJoints() : Joints();
        var parts = splitter.Split(words.TrimEnd('.')).Select(ReadPart).ToArray();
        if (parts.Length < 2 || parts.Any(part => part is null)) return null;
        if (parts.Any(part => part?.Kind == "discard"))
        {
            // A compound predicate keeps its subject until the sentence ends.
            var joints = splitter.Matches(words);
            for (var i = 1; i < parts.Length; i++)
                if (joints[i - 1].Value[0] != '.'
                    && parts[i - 1] is { Kind: "discard" or "mill" or "draw" or "lose" or "gain" } previous
                    && parts[i] is { Who.Length: 0, Kind: "discard" or "mill" or "draw" or "lose" or "gain" } part)
                    parts[i] = part with { Who = previous.Who };
        }
        else if (parts.Length > 3) return null;
        return new JoinedInstructionObservation(parts.Select(part => part!).ToArray());
    }

    private static Part? ReadPart(string printed)
    {
        if (printed.Length == 0) return null;
        var words = char.ToLowerInvariant(printed[0]) + printed[1..];
        if (PlayerInstruction().Match(words) is { Success: true } player)
        {
            var kind = player.Groups[2].Value;
            if (kind is "draws" or "discards" or "mills" or "gains" or "loses") kind = kind[..^1];
            return new(kind, Amount(player.Groups[3].Value), player.Groups[1].Value);
        }
        if (HandToTop().Match(words) is { Success: true } back)
            return new("back", Amount(back.Groups[1].Value));
        if (Damage().Match(words) is { Success: true } damage)
            return new("damage", Amount(damage.Groups[1].Value), damage.Groups[2].Value);
        if (Sweep().Match(words) is { Success: true } sweep)
            return new("sweep", Amount(sweep.Groups[1].Value));
        if (CounterThreshold().Match(words) is { Success: true } threshold)
            return new("threshold-draw", Amount(threshold.Groups[3].Value),
                threshold.Groups[1].Value, threshold.Groups[2].Value);
        if (Counters().Match(words) is { Success: true } counter)
            return new("counter", Amount(counter.Groups[1].Value), counter.Groups[3].Value, counter.Groups[2].Value);
        if (ResourceToken().Match(words) is { Success: true } token)
            return new("token", Amount(token.Groups[1].Value), Detail: token.Groups[2].Value + " Token");
        if (TokenWords.Of(char.ToUpperInvariant(printed[0]) + printed[1..]) is { } creature)
            return new("token", creature.Count, Token: creature);
        if (SkipTurnsEffectGame.Count(words) is > 0 and var skips) return new("skip", skips, "you");
        if (words == "investigate") return new("token", 1, Detail: "Clue Token");
        if (words == "populate") return new("populate", 1);
        if (words is "exile all graveyards" or "exile all cards from all graveyards") return new("bury", 1);
        if (words == "exile any number of target players' graveyards") return new("bury-one", 1, Detail: "player");
        if ((words.StartsWith("exile target ", StringComparison.Ordinal) || words.StartsWith("exile up to one target ", StringComparison.Ordinal))
            && words.EndsWith(" card from a graveyard", StringComparison.Ordinal))
            return new("exile", 1, Detail: words.Contains("artifact card", StringComparison.Ordinal) ? "artifact" : "card");
        return words is "destroy target land" or "destroy target creature" or "destroy that creature" ? new("destroy", 1, words[8..]) : null;
    }

    private static int Amount(string word) => word switch
    {
        "a" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "seven" => 7, "their hand" or "your hand" => int.MaxValue,
        _ => int.Parse(word, CultureInfo.InvariantCulture),
    };

    private IEnumerable<Player> Players(TestGame game, Player you, object? target, string words) => words switch
    {
        "each opponent" or "each other player" => Opponents(game, you),
        "each player" => InTurnOrder(game, you),
        "target opponent" or "target player" or "target player or planeswalker" or "any target" or "that player" or "that opponent" => target is Player player ? [player] : [],
        _ => [you],
    };

    private static IEnumerable<Player> Opponents(TestGame game, Player you) =>
        InTurnOrder(game, you).Where(seat => seat != you);

    private static IEnumerable<Player> InTurnOrder(TestGame game, Player you)
    {
        var seats = game.Players;
        var active = game.Context(you).ActivePlayer;
        var start = seats.ToList().IndexOf(active);
        return seats.Skip(start).Concat(seats.Take(start)).Where(seat => seat.IsInGame);
    }

    internal (int Life, int Draws, int Damage) SeatDelta(TestGame game, Player you, Player seat, Player target)
    {
        var life = 0;
        var draws = 0;
        var damage = 0;
        foreach (var part in _parts)
        {
            if (!Players(game, you, target, part.Who).Contains(seat)) continue;
            if (part.Kind == "gain") life += part.Count;
            if (part.Kind is "lose" or "damage") life -= part.Count;
            if (part.Kind == "damage") damage += part.Count;
            if (part.Kind == "draw") draws += part.Count;
        }
        return (life, draws, damage);
    }

    internal Action Watch(TestGame game, Player you, ICard source, object? target)
    {
        var check = WatchFirings(game, you, source, target);
        return () => check(1);
    }

    internal Action<int> WatchFirings(TestGame game, Player you, ICard source, object? target,
        int tokenMultiplier = 1, int counterMultiplier = 1, IReadOnlyList<Permanent>? dealers = null)
    {
        var turns = game.Services.ExtraTurns;
        var beforeSkips = turns.SkipsScheduledFor(you);
        var skipped = _parts.Where(part => part.Kind == "skip").Sum(part => part.Count);
        var trace = new List<Trace>();
        var tokens = new List<(Permanent Token, bool EntersTapped)>();
        var populate = Populates ? TokenFactory.CreateOnBattlefield(
            new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear]), you, game.Services.Zones) : null;
        var populated = new List<(KeywordActionEvent Event, bool ExiledFirst)>();
        var damageLoss = _parts.Any(part => part.Kind == "damage");
        var expectMills = _parts.Any(part => part.Kind == "mill");
        // A creature of each seat that lives through the sweep, so each hit is there to see (CR 120.4).
        IReadOnlyList<ICard> swept = _parts.Any(part => part.Kind == "sweep")
            ? game.Players.Select(seat => (ICard)game.Place(seat, "Craw Wurm")).ToArray() : [];
        var hit = new List<ICard?>();
        if (_parts.Any(part => part.Kind is "gain" or "lose"))
            game.Services.EventBus.Subscribe<LifeChangedEvent>(change =>
            {
                var amount = change.NewLife - change.PreviousLife;
                if (amount < 0 && damageLoss) return;
                trace.Add(new(amount > 0 ? "gain" : "lose", change.Player, Math.Abs(amount)));
            });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => trace.Add(new("draw", draw.Player, 1)));
        game.Services.EventBus.Subscribe<DiscardedEvent>(discard =>
        {
            if (!discard.WasCost) trace.Add(new("discard", discard.Player, 1));
        });
        game.Services.EventBus.Subscribe<Core.Domain.DomainEvents.DamageDealtEvent>(damage =>
        {
            if (damage.SourceCard != source) return;
            if (swept.Count > 0 && damage.TargetPlayer is null)
            {
                hit.Add(damage.TargetCard);
                trace.Add(new("sweep", null, damage.Amount));
            }
            else trace.Add(new("damage", damage.TargetPlayer, damage.Amount));
        });
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added =>
            trace.Add(new("counter", added.Target, added.Amount, added.CounterType.Name.ToLowerInvariant())));
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action is "Scry" or "Surveil" or "scry" or "surveil")
                trace.Add(new(action.Action.ToLowerInvariant(), action.Player, action.Amount));
            if (action.Action == "populate" && populate is not null)
            {
                populated.Add((action, target is not ICard exiled || exiled.Zone == ZoneType.Exile));
                trace.Add(new("populate", action.Player, action.Amount));
            }
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token)
            {
                // CR 614.12: an opposing Thalia makes creature tokens enter tapped.
                var entersTapped = token.IsEffectivelyCreature() && game.Players.Any(seat => seat != you
                    && seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
                tokens.Add((token, entersTapped));
                if (!Populates || token.Name != populate?.Name) trace.Add(new("token", token.Controller, 1));
            }
            if (expectMills && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard)
                trace.Add(new("mill", move.Card.Owner, 1));
            if (move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Library)
                trace.Add(new("back", move.Card.Owner, 1));
            if ((move.Card == target || (move.Card is Permanent moved && dealers?.Contains(moved) == true))
                && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard)
                trace.Add(new("destroy", move.Card, 1));
        });

        // Whole graveyards go: one card in each shows it (CR 404.2, 701.13a).
        IReadOnlyList<ICard> buried = _parts.Any(part => part.Kind == "bury")
            ? game.Players.Select(seat => (ICard)game.Place(seat, "Grizzly Bears", ZoneType.Graveyard)).ToArray()
            : _parts.Any(part => part.Kind == "bury-one") && target is Player owner
                ? [game.Place(owner, "Grizzly Bears", ZoneType.Graveyard)] : target is ICard card && GraveyardTarget is not null ? [card] : [];

        // Snapshot the hand after paying the costs, before observing the resolution.
        var hands = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Hand.Count);
        var expected = new List<Trace>();
        var counterBefore = (source as Permanent)?.Counters.Count(CounterType.Quest) ?? 0;
        var questAdded = 0;
        foreach (var part in _parts)
        {
            switch (part.Kind)
            {
                case "draw":
                case "discard":
                case "mill":
                case "back":
                    foreach (var seat in Players(game, you, target, part.Who))
                    {
                        var count = part.Kind is "draw" or "mill" ? part.Count : Math.Min(hands[seat], part.Count);
                        for (var i = 0; i < count; i++) expected.Add(new(part.Kind, seat, 1));
                        if (part.Kind != "mill") hands[seat] += part.Kind == "draw" ? count : -count;
                    }
                    break;
                case "counter":
                    var recipient = part.Who.Contains("target ", StringComparison.Ordinal) ? target as Permanent : source;
                    if (recipient is Permanent { IsPresentOnBattlefield: true })
                    {
                        expected.Add(new("counter", recipient, part.Count * counterMultiplier, part.Detail));
                        if (part.Detail == "quest") questAdded = part.Count * counterMultiplier;
                    }
                    break;
                case "threshold-draw":
                    expected.Add(new("threshold-draw", you, part.Count, part.Who));
                    break;
                case "skip":
                case "bury":
                case "bury-one":
                case "exile":
                    break;
                case "destroy":
                    if (part.Who == "that creature") expected.Add(new("destroy", null, 1));
                    else if (target is not null) expected.Add(new("destroy", target, 1));
                    break;
                case "sweep":
                    for (var i = 0; i < swept.Count; i++) expected.Add(new("sweep", null, part.Count));
                    break;
                case "token":
                    for (var i = 0; i < part.Count * tokenMultiplier; i++) expected.Add(new("token", you, 1));
                    break;
                default:
                    foreach (var seat in Players(game, you, target, part.Who)) expected.Add(new(part.Kind, seat, part.Count));
                    break;
            }
        }

        return firings =>
        {
            if (DestroysDealer) Assert.Equal(firings, dealers?.Count);
            Assert.Equal(Enumerable.Range(0, firings).SelectMany(firing => expected.SelectMany(step => step switch
            {
                { Kind: "destroy", Who: null } => [step with { Who = dealers![firing] }],
                { Kind: "threshold-draw" } => counterBefore + (firing + 1) * questAdded >= Amount(step.Detail)
                    ? Enumerable.Repeat(new Trace("draw", you, 1), step.Amount) : [],
                _ => (IEnumerable<Trace>)[step],
            })), trace);
            Assert.All(swept, card => Assert.Equal(firings, hit.Count(taken => ReferenceEquals(taken, card))));
            if (skipped > 0) Assert.Equal(beforeSkips + skipped * firings, turns.SkipsScheduledFor(you));
            Assert.All(buried, card => Assert.Equal(firings == 0 ? ZoneType.Graveyard : ZoneType.Exile, card.Zone));
            foreach (var (action, exiledFirst) in populated)
            {
                var copy = Assert.IsAssignableFrom<Permanent>(Assert.Single(action.Objects));
                Assert.NotSame(populate, copy);
                Assert.Equal(populate!.Name, copy.Name);
                Assert.Same(you, copy.Controller);
                Assert.True(exiledFirst);
            }
            var next = 0;
            foreach (var part in Enumerable.Range(0, firings).SelectMany(_ => _parts).Where(part => part.Kind == "token"))
                for (var i = 0; i < part.Count * tokenMultiplier; i++)
                {
                    var (token, entersTapped) = tokens[next++];
                    Assert.Same(you, token.Owner);
                    if (part.Token is { } creature) creature.Check(token, "joined token instruction", entersTapped);
                    else Assert.Equal(part.Detail, token.Name);
                }
        };
    }
}
