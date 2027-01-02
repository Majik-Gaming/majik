using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record DiscardInstructionGame(string Who, int Count, bool AtRandom)
{
    [GeneratedRegex(@"^(?:(?:you may have )?(target opponent|target player|each player|each opponent|that player|defending player) discards? |(discard) )(a card|two cards|three cards|four cards|five cards|six cards|seven cards|X cards|(?:their|your) hand|all the cards in (?:their|your) hand)(?: at random)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

    internal bool Targets => Who is "target player" or "target opponent";
    internal bool NamesPlayer => Who is "that player" or "defending player";

    internal static DiscardInstructionGame? Read(string words, int x = BoardSpellGame.X)
    {
        var match = Printed().Match(words);
        if (!match.Success) return null;
        var who = match.Groups[1].Success ? match.Groups[1].Value.ToLowerInvariant() : "discard";
        var count = match.Groups[3].Value.ToLowerInvariant() switch
        {
            "a card" => 1,
            "two cards" => 2,
            "three cards" => 3,
            "four cards" => 4,
            "five cards" => 5,
            "six cards" => 6,
            "seven cards" => 7,
            "x cards" => x,
            _ => int.MaxValue,
        };
        return new(who, count, words.EndsWith(" at random", StringComparison.Ordinal));
    }

    internal bool Names(Player seat, Player controller, Player? named) => Who switch
    {
        "discard" => seat == controller,
        "each player" => true,
        "each opponent" => seat != controller,
        _ => seat == named,
    };

    internal static void FillHands(TestGame game)
    {
        foreach (var seat in game.Players)
            foreach (var name in new[] { "Forest", "Island", "Swamp", "Mountain", "Plains" })
                game.Place(seat, name, ZoneType.Hand);
    }

    internal static Func<Player, int> ObserveQuestions(TestGame game)
    {
        var questions = new DecisionLog();
        questions.Attach(game.Game);
        return seat => questions.Entries.Count(entry => entry.Decision is ChooseOne<ICard>
            { Context.Reason: DecisionReason.FromHand } decision && decision.For == seat);
    }

    internal Action<int> Watch(TestGame game, Player you, Player? named, bool includesMyriadCopies = false)
    {
        var before = game.Players.Select(seat => (Seat: seat, Hand: seat.Zones.Hand.Count)).ToArray();
        var events = game.Record<DiscardedEvent>();
        return times =>
        {
            foreach (var (seat, hand) in before)
            {
                var affected = Names(seat, you, named) || includesMyriadCopies && game.Game.AreOpponents(you.Id, seat.Id);
                var expected = affected ? Math.Min(hand, (long)Count * times) : 0;
                Assert.Equal(expected, events.Count(item => item.Player == seat));
            }
        };
    }
}
