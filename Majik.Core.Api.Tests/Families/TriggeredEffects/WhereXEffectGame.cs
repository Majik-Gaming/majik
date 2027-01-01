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

    private static readonly PerGame<HashSet<Player>> Attacks = new();
    private static readonly PerGame<int> Colors = new();

    /// <summary>Whether the words count the colors spent to cast the source, so that the game has to cast it.</summary>
    internal static bool ReadsColors(TriggeredWords words) =>
        words.Own is WhereXEffectGame && Parse(words.OwnWords!)!.Value.Noun == CountedBoostWords.ColorsSpent;

    /// <summary>The source is cast with its printed cost and resolves, its entry trigger left waiting. Converge counts the
    /// colors really spent (CR 106.1, 601.2h).</summary>
    internal static async Task<Majik.Core.Cards.Permanent> Cast(TestGame game, Player caster, Majik.Core.Cards.Card source)
    {
        var mana = SpellLines.Mana(source.ManaCost ?? "");
        game.SetTurn(caster);
        game.Place(caster, source, Majik.Core.Zones.ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, source), "the source is cast");
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());
        Colors[game] = "WUBRG".Count(mana.Contains);
        return Assert.IsAssignableFrom<Majik.Core.Cards.Permanent>(source);
    }

    /// <summary>CR 707.2: a copy made on the battlefield was never cast, so no mana was spent on it.</summary>
    internal static void Uncast(TestGame game) => Colors[game] = 0;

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
        return noun is Attacked or CountedBoostWords.ColorsSpent || Counted(noun) is not null
            ? (draws, yours, theirs, noun) : null;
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
        if (noun == CountedBoostWords.ColorsSpent) return;
        if (noun == Speed)
        {
            Majik.Core.Keywords.SpeedRules.Change(you, 2);
            Majik.Core.Keywords.SpeedRules.Change(game.Players.First(seat => seat != you), 4);
            return;
        }
        if (noun == Attacked)
        {
            var players = Attacks[game] = [];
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
            Attacked => Attacks[game].Count,
            CountedBoostWords.ColorsSpent => Colors.TryGetValue(game, out var spent) ? spent
                : throw new InvalidOperationException("The source was not cast, though the line counts the colors spent on it."),
            _ => Counted(noun)!.Count(game, you, named.FirstOrDefault()),
        };
        Assert.True(x > 0 || noun == CountedBoostWords.ColorsSpent, $"the game counts nothing for '{noun}', so it proves nothing");
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? draws * x * firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + (seat == mine ? yours : theirs) * x * firings, now[seat].Life);
        }
    }
}
