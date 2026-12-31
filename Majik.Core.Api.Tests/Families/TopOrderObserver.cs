using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the written selection independently of the definition that plays it.</summary>
internal sealed partial class TopOrderObserver(TestGame game, Player viewer, string words, Player? libraryOwner = null, bool sharedLibrary = false)
{
    [GeneratedRegex(@"^(?:you may )?look at the top (?:(?<n>two|three|four|five|X) cards|card) of (?<who>your|target player's|target opponent's|each player's) library",
        RegexOptions.IgnoreCase)]
    private static partial Regex Opening();

    internal static bool Reads(string words) => Opening().IsMatch(words)
        && !TopTakeObserver.Reads(words)
        && !KinshipEffectGame.Reads(words)
        && !words.Contains(" from among them", StringComparison.OrdinalIgnoreCase)
        && !words.Contains("Exile the rest", StringComparison.Ordinal)
        && (!LookAssignmentsObserver.Reads(words)
            || words.Contains("and the rest on top of your library in any order", StringComparison.Ordinal))
        && !words.Contains("the bottom of your library, and exile", StringComparison.Ordinal);

    private static bool Targets(string words) => Opening().Match(words).Groups["who"].Value.StartsWith("target ", StringComparison.Ordinal);
    internal static bool TargetsPlayer(string words) => Reads(words) && Targets(words);
    internal static bool TargetsOpponent(string words) => Reads(words)
        && Opening().Match(words).Groups["who"].Value == "target opponent's";

    internal Player Owner => libraryOwner ?? (Targets(words) ? InstructionGame.Opponent(game, viewer) : viewer);
    private bool Orders => words.Contains("in any order", StringComparison.Ordinal);
    private bool Picks => words.Contains("put one of", StringComparison.OrdinalIgnoreCase)
        || words.Contains("exile one", StringComparison.Ordinal) || words.Contains("you may put that card", StringComparison.OrdinalIgnoreCase);
    private bool MovesRest => words.Contains("Put the rest", StringComparison.Ordinal);
    private bool Takes => words.Contains("into your hand", StringComparison.Ordinal);
    private bool Exiles => words.Contains("exile one", StringComparison.Ordinal);
    private bool Bottoms => words.Contains("on the bottom", StringComparison.Ordinal);
    private bool Keeps => words.Contains("You may put one of", StringComparison.Ordinal) && MovesRest;
    private bool Draws => words.EndsWith("Draw a card", StringComparison.Ordinal);
    private readonly IReadOnlyList<CardRevealedEvent> _looks = game.Record<CardRevealedEvent>();
    private IReadOnlyList<ICard>? _order;
    private ICard? _picked;
    private int _answers;

    internal void Stock()
    {
        foreach (var name in new[] { "Wastes", "Memnite", "Island", "Grizzly Bears", "Plains", "Forest", "Sol Ring", "Mountain" })
            game.Place(Owner, name, ZoneType.Library);
        if (words.Contains("number of cards in your hand", StringComparison.Ordinal))
            foreach (var name in new[] { "Island", "Forest", "Plains" }) game.Place(viewer, name, ZoneType.Hand);
        if (words.Contains("number of Wizards", StringComparison.Ordinal))
        {
            game.Place(viewer, "Prodigal Sorcerer", ZoneType.Battlefield);
            game.Place(InstructionGame.Opponent(game, viewer), "Prodigal Sorcerer", ZoneType.Battlefield);
        }
        if (words.Contains("number of basic land types", StringComparison.Ordinal))
            game.Place(viewer, "Forest", ZoneType.Battlefield);
    }

    private int Count() => Opening().Match(words).Groups["n"].Value.ToUpperInvariant() switch
    {
        "TWO" => 2, "THREE" => 3, "FOUR" => 4, "FIVE" => 5,
        "X" when words.Contains("cards in your hand", StringComparison.Ordinal) => viewer.Zones.Hand.Count,
        "X" when words.Contains("Wizards", StringComparison.Ordinal) =>
            game.Players.Sum(seat => seat.Zones.Battlefield.CardsView.Count(card =>
                CurrentCharacteristics.HasSubtype(card, CardSubtype.Wizard))),
        "X" when words.Contains("basic land types", StringComparison.Ordinal) => 1,
        "X" => 3,
        _ => 1,
    };

    internal void Queue(int repetitions = 1)
    {
        var script = game.Script(viewer);
        for (var i = 0; i < repetitions; i++)
        {
            if (Picks && !(!Keeps && Count() == 1 && !words.Contains("may put that", StringComparison.OrdinalIgnoreCase)))
                script.QueueLibraryPick(options =>
                {
                    var offered = Owner.Zones.Library.CardsView.Take(Count()).ToArray();
                    Assert.Equal(offered, options);
                    _answers++;
                    return _picked = offered.Last();
                });
            if (Orders && Count() - (Picks ? 1 : 0) > 1)
                script.QueueChoice(options =>
                {
                    var offered = Owner.Zones.Library.CardsView.Take(Count()).Where(card => card != _picked).ToArray();
                    Assert.Equal(offered, options.Cast<ICard>());
                    _answers++;
                    _order = (sharedLibrary ? offered.OrderBy(card => card.Name, StringComparer.Ordinal) : offered.Reverse()).ToArray();
                    return _order.Cast<object>().ToArray();
                });
            if (words.Contains("shuffle", StringComparison.Ordinal)) script.QueueYesNo(false);
        }
    }

    internal Action<int> Watch()
    {
        var answered = _answers;
        var looked = _looks.Count;
        var available = Owner.Zones.Library.Count;
        return times =>
        {
            var looks = _looks.Skip(looked).Where(e => e.Viewers?.Contains(viewer) == true).ToArray();
            Assert.All(looks, look =>
            {
                Assert.Same(Owner, look.Player);
                Assert.Equal(new[] { viewer }, look.Viewers);
            });
            if (times <= 1 || !Picks)
                Assert.Equal(Math.Min(available, Count()) * times, looks.Length);
            else
                Assert.InRange(looks.Length, times, Count() * times);

            if (!Orders && !Picks)
                return;

            if (times == 0)
            {
                Assert.Equal(answered, _answers);
                return;
            }
            if (Orders && _order is { } order)
                Assert.Equal(order.Skip(Draws ? 1 : 0), Owner.Zones.Library.CardsView.Take(order.Count - (Draws ? 1 : 0)));
            if (!Picks) return;

            var seen = looks.TakeLast(Count()).Select(look => look.Card).ToArray();
            var picked = _picked;
            var graveyardReplaced = game.Players.Any(seat => seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Rest in Peace"));
            var graveyard = graveyardReplaced ? ZoneType.Exile : ZoneType.Graveyard;
            if (picked is not null)
            {
                Assert.Contains(picked, seen);
                if (Keeps) Assert.Same(picked, Owner.Zones.Library.CardsView[0]);
                else if (Bottoms) Assert.Same(picked, Owner.Zones.Library.CardsView[^1]);
                else Assert.Equal(Exiles ? ZoneType.Exile : Takes ? ZoneType.Hand : graveyard, picked.Zone);
            }
            foreach (var other in seen.Where(card => card != picked))
                Assert.Equal(MovesRest && !Bottoms ? graveyard : ZoneType.Library, other.Zone);
        };
    }
}
