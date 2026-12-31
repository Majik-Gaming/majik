using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class DepartureInstructionGame : TriggeredEffectGame
{
    private sealed record Victim(Guid Id, Player Owner, Player Controller, bool Token, int Power, int Toughness, bool Accepts);
    private readonly ConditionalWeakTable<TestGame, Victim> _victims = [];
    private readonly ConditionalWeakTable<TestGame, List<LibraryShuffledEvent>> _shuffles = [];
    private const string Search = "you may search your library for a basic land card, put that card onto the battlefield tapped, then shuffle";

    internal override string Id => "departure-instruction";
    internal override (string Trigger, string Effect) Example => ("When enchanted creature dies",
        "return that card to the battlefield under your control");

    [GeneratedRegex(@"^(?:~|it) deals (?<amount>\d+|damage equal to that creature's toughness(?= to)) ?(?:damage )?to (?:that (?:artifact|land|creature)|the creature)'s controller$")]
    private static partial Regex Damage();

    [GeneratedRegex(@"^(?:(?:its|that creature's) controller|that player) loses (?<amount>\d+ life|life equal to its (?:power|toughness))(?: and you gain life equal to its toughness)?$")]
    private static partial Regex Loss();

    private static bool Draws(string words) => words is "its controller draws a card" or "that creature's controller may draw a card";
    private static bool Returns(string words) => words.StartsWith("return that card to ", StringComparison.Ordinal)
        || words.StartsWith("return it to ", StringComparison.Ordinal) || words == "put that card on top of your library";
    private static bool Gains(string words) => words is "you gain life equal to that creature's toughness"
        or "you gain life equal to its toughness" or "you gain life equal to its power";

    internal static TriggeredWords? Reading(string trigger, string effect) =>
        TriggeredEffectGame.Reading(trigger, effect, All.OfType<DepartureInstructionGame>());

    internal override TriggeredWords? Read(string trigger, string effect) =>
        TriggeredLineGames.IsWatchedDeparture(trigger)
        && (effect == Search || Returns(effect) || Draws(effect) || Gains(effect) || Damage().IsMatch(effect) || Loss().IsMatch(effect))
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = effect == Search } : null;

    internal void BeforeMove(TestGame game, Player you, TriggeredWords words, ZoneMove move, bool fires, bool accepts = true)
    {
        var card = (Permanent)move.Card;
        var controller = card.Controller!;
        _victims.AddOrUpdate(game, new(card.InstanceId, card.Owner!, controller, card.IsToken,
            Math.Max(0, card.GetEffectivePower()), Math.Max(0, card.GetEffectiveToughness()), accepts));
        if (fires && words.OwnWords == "that creature's controller may draw a card")
            game.Script(controller).QueueYesNo(accepts);
        if (fires && words.OwnWords == Search)
        {
            _shuffles.AddOrUpdate(game, game.Record<LibraryShuffledEvent>());
            game.Script(you).QueueLibraryPick(cards => cards.First(card => card.Name == "Forest"));
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.Equal(1, firings);
        var victim = _victims.GetValue(game, _ => throw new InvalidOperationException("Missing departure witness."));
        var effect = words.OwnWords!;
        var hit = Damage().Match(effect);
        var loss = Loss().Match(effect);
        var lost = hit.Success ? Amount(hit.Groups["amount"].Value, victim)
            : loss.Success ? Amount(loss.Groups["amount"].Value, victim) : 0;
        var gain = Gains(effect) || effect.Contains(" and you gain ", StringComparison.Ordinal)
            ? effect.EndsWith("power", StringComparison.Ordinal) ? victim.Power : victim.Toughness : 0;
        var charged = effect.StartsWith("that player loses ", StringComparison.Ordinal)
            && words.Trigger.Contains("a player's graveyard", StringComparison.Ordinal) ? victim.Owner : victim.Controller;
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            Assert.Equal(was[i].Life + (seat == you ? gain : 0) - (seat == charged ? lost : 0), now[i].Life);
            Assert.Equal(was[i].Hand.Count + (seat == victim.Controller && victim.Accepts && Draws(effect) ? 1 : 0)
                + (seat == victim.Owner && !victim.Token && effect.EndsWith("owner's hand", StringComparison.Ordinal) ? 1 : 0),
                now[i].Hand.Count);
        }

        if (effect == Search)
        {
            var youSeat = game.Players.ToList().IndexOf(you);
            Assert.Equal(was[youSeat].Library - 1, now[youSeat].Library);
            Assert.True(you.Zones.Battlefield.GetCards().OfType<Permanent>().Last(land => land.Name == "Forest").IsTapped);
            Assert.Same(you, Assert.Single(_shuffles.GetValue(game, _ => [])).Player);
            return;
        }

        if (!Returns(effect)) return;
        var cards = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards())
            .Where(card => card.InstanceId == victim.Id).ToList();
        if (victim.Token)
        {
            Assert.Empty(cards);
            return;
        }

        if (effect.EndsWith("library", StringComparison.Ordinal))
            Assert.Equal(victim.Id, you.Zones.Library.GetCards().First().InstanceId);
        else if (effect.EndsWith("owner's hand", StringComparison.Ordinal))
            Assert.Contains(victim.Owner.Zones.Hand.GetCards(), card => card.InstanceId == victim.Id);
        else
        {
            var returned = Assert.IsType<Permanent>(Assert.Single(cards), exactMatch: false);
            Assert.Same(effect.EndsWith("owner's control", StringComparison.Ordinal) ? victim.Owner : you, returned.Controller);
            Assert.Equal(effect.Contains("tapped", StringComparison.Ordinal), returned.IsTapped);
        }
    }

    internal override int[]? DamageTo(TestGame game, Player you, TriggeredWords words)
    {
        var victim = _victims.GetValue(game, _ => throw new InvalidOperationException("Missing departure witness."));
        var damage = Damage().Match(words.OwnWords!);
        return [.. game.Players.Select(player => damage.Success && player == victim.Controller
            ? Amount(damage.Groups["amount"].Value, victim) : 0)];
    }

    private static int Amount(string words, Victim victim) => words.EndsWith("power", StringComparison.Ordinal)
        ? victim.Power : words.EndsWith("toughness", StringComparison.Ordinal) ? victim.Toughness
        : int.Parse(words.Split(' ')[0], CultureInfo.InvariantCulture);
}
