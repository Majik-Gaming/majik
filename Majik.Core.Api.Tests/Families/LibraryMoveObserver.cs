using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Reads the printed placement and checks the path of the moved card and the owner's library order.</summary>
internal sealed partial record LibraryMoveObserver(string Words, string Subject, string Place)
{
    [GeneratedRegex(@"^(?:put|shuffle) (.+?)(?: on (?:top|the bottom|your choice of the top or bottom) of| into) (?:its owner's|your) library(?: (?:second|third|fourth) from the top| just beneath the top X cards of that library(?:, where X is the number of Plains you control)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

    internal static LibraryMoveObserver? Read(string words) =>
        Printed().Match(words) is { Success: true } match
            ? new(words, match.Groups[1].Value, words[(match.Groups[1].Index + match.Groups[1].Length)..])
            : null;

    internal bool HasTarget => Subject.Contains("target ", StringComparison.Ordinal);
    internal bool Shuffles => Words.StartsWith("shuffle ", StringComparison.OrdinalIgnoreCase);
    internal bool ChoosesEnd => Place.Contains("your choice", StringComparison.Ordinal);

    internal int Index => Place switch
    {
        _ when Place.Contains("the bottom", StringComparison.Ordinal) && !ChoosesEnd => int.MaxValue,
        _ when Place.Contains(" second ", StringComparison.Ordinal) => 1,
        _ when Place.Contains(" third ", StringComparison.Ordinal) => 2,
        _ when Place.Contains(" fourth ", StringComparison.Ordinal) => 3,
        _ when Place.Contains(" beneath ", StringComparison.Ordinal) => BoardSpellGame.X,
        _ => 0,
    };

    internal Card Target(TestGame game, Player you, Player opponent, int index)
    {
        var noun = Subject[(Subject.IndexOf("target ", StringComparison.Ordinal) + "target ".Length)..];
        var side = noun.EndsWith(" you control", StringComparison.Ordinal) || noun.EndsWith(" you own", StringComparison.Ordinal)
            || noun.EndsWith(" from your graveyard", StringComparison.Ordinal) ? you : opponent;
        if (noun.Contains(" graveyard", StringComparison.Ordinal))
        {
            var name = noun switch
            {
                _ when noun.StartsWith("creature card", StringComparison.Ordinal) => "Grizzly Bears",
                _ when noun.StartsWith("enchantment card", StringComparison.Ordinal) => "Pacifism",
                _ when noun.StartsWith("land card", StringComparison.Ordinal) => "Forest",
                _ => "Howling Mine",
            };
            return game.Place(side, name, ZoneType.Graveyard);
        }
        if (noun is "attacking or blocking creature" or "attacking creature")
        {
            var attacker = (Permanent)game.Place(side, "Grizzly Bears");
            game.SetTurn(side, StepStateType.DeclareAttackers);
            LiveAttack.Declare(side, you, attacker);
            return attacker;
        }
        if (noun == "creature with flying") return game.Place(side, "Wind Drake");
        if (noun == "creature with power 4 or greater") return game.Place(side, "Colossal Dreadmaw");
        if (noun == "tapped creature")
        {
            var card = (Permanent)game.Place(side, "Grizzly Bears");
            card.Tap();
            return card;
        }
        if (noun.Contains("historic", StringComparison.Ordinal)) return game.Place(side, "Howling Mine");
        foreach (var ending in new[] { " you control", " you own" })
            if (noun.EndsWith(ending, StringComparison.Ordinal)) noun = noun[..^ending.Length];
        if (noun == "nonland permanent") noun = "permanent";
        return TapNouns.Fodder(game, side,
            noun.Replace(", or ", " or ", StringComparison.Ordinal).Replace(", ", " or ", StringComparison.Ordinal), index);
    }

    internal void Stock(TestGame game, Player you)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 4; i++) game.Place(seat, "Forest", ZoneType.Library);
        if (Place.Contains("where X is ", StringComparison.Ordinal))
            for (var i = 0; i < Index; i++) game.Place(you, "Plains");
    }

    internal Action<int> Watch(TestGame game, IReadOnlyList<Card> cards, Player? sourceOwner = null)
    {
        var libraries = game.Players.ToDictionary(seat => seat, seat => seat.Zones.Library.GetCards().ToList());
        var moves = game.Record<CardMovedEvent>();
        var shuffles = Shuffles ? game.Record<LibraryShuffledEvent>() : null;
        return times =>
        {
            var arriving = cards.Take(times).ToArray();
            var placed = moves.Where(move => move.ToZone == ZoneType.Library && arriving.Contains(move.Card))
                .Select(move => move.Card).ToArray();
            Assert.Equal(arriving.Select(card => card.InstanceId).Order(), placed.Select(card => card.InstanceId).Order());
            foreach (var (owner, expected) in libraries)
            {
                // Separate abilities can choose their targets in one order and resolve in the opposite order (CR 608.1).
                var owned = placed.Where(card => card.Owner == owner).ToArray();
                foreach (var card in owned.Where(card => card is not Permanent { IsToken: true }))
                    expected.Insert(Math.Min(Index, expected.Count), card);
                var actual = owner.Zones.Library.GetCards();
                if (Shuffles && (owned.Length > 0 || times > 0 && owner == sourceOwner))
                    Assert.Equal(expected.Select(card => card.InstanceId).Order(), actual.Select(card => card.InstanceId).Order());
                else Assert.Equal(expected, actual);
            }
            if (shuffles is not null)
                Assert.Equal(sourceOwner is not null ? times : arriving.Length, shuffles.Count);
        };
    }
}
