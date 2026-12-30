using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[you draw X cards and lose X life], where X is the number of [count]" in the whole-card games of a triggered
/// line: the instructions and the count are read from the words here, and the count from the board or, for the opponents
/// attacked, from the attacks the game publishes (CR 508.6), never from the engine's reading.</summary>
internal sealed class WhereXEffectGame : TriggeredEffectGame
{
    private const string WhereX = ", where X is the number of ";
    private const string Attacked = "opponents you attacked this turn";
    private const string Speed = "your speed";
    private const string SpeedSuffix = ", where X is " + Speed;

    private readonly PerGame<HashSet<Player>> _attacked = new();

    internal override string Id => "where-x";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "you draw X cards and you lose X life" + WhereX + "Vampires you control");

    internal override TriggeredWords? Read(string trigger, string effect) => Parse(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    // Cards drawn, your life and each opponent's life, per one of X; and the words of the count.
    private static (int Draws, int Yours, int Theirs, string Noun)? Parse(string effect)
    {
        if (effect == "you draw X cards and lose X life" + SpeedSuffix) return (1, -1, 0, Speed);
        var at = effect.IndexOf(WhereX, StringComparison.Ordinal);
        if (at < 0) return null;
        var (draws, yours, theirs) = (0, 0, 0);
        foreach (var instruction in effect[..at].Split(" and "))
        {
            switch (instruction)
            {
                case "you draw X cards" or "draw X cards": draws++; break;
                case "you lose X life" or "lose X life": yours--; break;
                case "you gain X life" or "gain X life": yours++; break;
                case "each opponent loses X life": theirs--; break;
                default: return null;
            }
        }

        var noun = effect[(at + WhereX.Length)..];
        return noun == Attacked || Counted(noun) is not null ? (draws, yours, theirs, noun) : null;
    }

    // The shared counted words name one of the kind: "Vampires you control" is each "Vampire you control".
    private static CountedWords? Counted(string noun)
    {
        var space = noun.IndexOf(' ', StringComparison.Ordinal);
        return space > 1 && noun[space - 1] == 's' && char.IsUpper(noun[0])
            ? CountedWords.Of("draw a card for each " + noun[..(space - 1)] + noun[space..])
            : CountedWords.Of("draw cards equal to the number of " + noun);
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Majik.Core.Cards.Permanent?> source)
    {
        var noun = Parse(words.OwnWords!)!.Value.Noun;
        if (noun == Speed)
        {
            Majik.Core.Keywords.SpeedRules.Change(you, 2);
            Majik.Core.Keywords.SpeedRules.Change(game.Players.First(seat => seat != you), 4);
            return;
        }
        if (noun == Attacked)
        {
            var players = _attacked[game] = [];
            game.Services.EventBus.Subscribe<CreatureAttacksEvent>(attack =>
            {
                if (attack.DefendingPlayerOrPlaneswalker is Player player && attack.Attacker.Controller == you) players.Add(player);
            });
            return;
        }

        Counted(noun)!.Arrange(game);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Majik.Core.Cards.Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var (draws, yours, theirs, noun) = Parse(words.OwnWords!)!.Value;
        var x = noun switch
        {
            Speed => 2,
            Attacked => _attacked[game].Count,
            _ => Counted(noun)!.Count(game, you, named.FirstOrDefault()),
        };
        Assert.True(x > 0, $"the game counts nothing for '{noun}', so it proves nothing");
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? draws * x * firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + (seat == mine ? yours : theirs) * x * firings, now[seat].Life);
        }
    }
}
