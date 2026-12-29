using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2f-h, 702.51a, 702.66a, 702.126a, 702.132a. The offer of a spell whose price can be paid with
/// other objects, against a plain search over everything each object could do: one use for each object.</summary>
public sealed class SpellPaymentOfferSearchTests(ITestOutputHelper output)
{
    // Outputs: each string is what one tap of it can make.
    private sealed record Piece(string Name, bool Artifact, bool Creature, string Colours, string[] Outputs);
    private static readonly Piece[] Pieces =
    [
        new("Island", false, false, "", ["U"]),
        new("Forest", false, false, "", ["G"]),
        new("Plains", false, false, "", ["W"]),
        new("Tropical Island", false, false, "", ["U", "G"]),
        new("Wastes", false, false, "", ["C"]),
        new("Seat of the Synod", true, false, "", ["U"]),
        new("Ornithopter", true, true, "", []),
        new("Bonesplitter", true, false, "", []),
        new("Sol Ring", true, false, "", ["CC"]),
        new("Llanowar Elves", false, true, "G", ["G"]),
        new("Grizzly Bears", false, true, "G", []),
        new("Savannah Lions", false, true, "W", []),
        new("Silver Myr", true, true, "", ["U"]),
        new("Lotus Petal", true, false, "", ["W", "U", "B", "R", "G"]),
    ];

    private sealed record Price(string Name, string Cost, int Generic, string Pips, string[] Keywords);
    private static readonly Price[] Prices =
    [
        new("S1", "{3}{U}{U}", 3, "UU", ["Improvise"]),
        new("S2", "{2}{U}{G}", 2, "UG", ["Improvise", "Convoke"]),
        new("S3", "{3}{G}", 3, "G", ["Convoke"]),
        new("S4", "{3}{U}", 3, "U", ["Delve"]),
        new("S5", "{4}{G}{U}", 4, "GU", ["Delve", "Improvise"]),
        new("S6", "{3}{W}{U}", 3, "WU", ["Convoke", "Delve"]),
        new("S7", "{3}{U}", 3, "U", ["Assist"]),
        new("S8", "{4}{U}{C}", 4, "UC", ["Improvise", "Assist"]),
        new("S9", "{5}", 5, "", ["Improvise"]),
    ];

    private static bool Payable(Price p, List<Piece> board, int grave, int helper, bool dawn)
    {
        var generic = p.Generic;
        if (p.Keywords.Contains("Delve")) generic = Math.Max(0, generic - grave);
        if (p.Keywords.Contains("Assist")) generic = Math.Max(0, generic - helper);
        var improvise = p.Keywords.Contains("Improvise");
        var convoke = p.Keywords.Contains("Convoke");
        var seen = new HashSet<(int, string, string)>();
        return Go(0, generic, p.Pips, "");

        bool Go(int i, int gen, string pips, string mana)
        {
            if (Done(gen, pips, mana)) return true;
            if (i == board.Count) return false;
            var key = string.Concat(mana.Order());
            if (!seen.Add((i * 100 + gen, pips, key))) return false;
            var b = board[i];
            if (Go(i + 1, gen, pips, mana)) return true;
            foreach (var o in b.Outputs)
                if (Go(i + 1, gen, pips, mana + (dawn ? new string(o.Select(c => c == 'C' ? 'C' : 'W').ToArray()) : o))) return true;
            if (((improvise && b.Artifact) || (convoke && b.Creature)) && gen > 0 && Go(i + 1, gen - 1, pips, mana)) return true;
            if (convoke && b.Creature)
                foreach (var c in b.Colours)
                    if (pips.IndexOf(c) is >= 0 and var at && Go(i + 1, gen, pips.Remove(at, 1), mana)) return true;
            return false;
        }

        bool Done(int gen, string pips, string mana)
        {
            if (mana.Length < gen + pips.Length) return false;
            // exact symbols first, then white under False Dawn
            var pool = mana.ToList();
            var open = 0;
            foreach (var c in pips) if (!pool.Remove(c)) { if (c == 'C') return false; open++; }
            if (open > 0)
            {
                if (!dawn) return false;
                for (; open > 0; open--) if (!pool.Remove('W')) return false;
            }
            return pool.Count >= gen;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASpellIsOfferedExactlyWhenSomePaymentExists(int seed)
    {
        var random = new System.Random(seed);
        var wrong = new List<string>();
        int yes = 0, no = 0;
        for (var trial = 0; trial < 200; trial++)
        {
            var board = Enumerable.Range(0, random.Next(1, 7)).Select(_ => Pieces[random.Next(Pieces.Length)]).ToList();
            var grave = random.Next(0, 4);
            var help = random.Next(0, 4);
            var dawn = random.Next(4) == 0;
            using var game = new TestGame();
            foreach (var b in board) game.Place(game.Alice, b.Name);
            for (var i = 0; i < grave; i++) game.Place(game.Alice, i % 2 == 0 ? "Forest" : "Grizzly Bears", ZoneType.Graveyard);
            for (var i = 0; i < help; i++) game.Place(game.Bob, "Wastes");
            if (dawn) game.Services.Replacements.Register(new ReplaceColoredMana(game.Alice, ManaColor.White));
            var cards = Prices.Select(p =>
            {
                var b = CardDefinition.Creature(p.Name, p.Cost, 2, 2);
                foreach (var k in p.Keywords) b = b.WithKeyword(k);
                return (p, card: game.Place(game.Alice, DefinitionBuild.Build(b.Build(), game.Alice), ZoneType.Hand));
            }).ToArray();
            var offer = KeywordLines.Offer(game, game.Alice).CastableCardIds.ToHashSet();
            foreach (var (p, card) in cards)
            {
                var expected = Payable(p, board, grave, help, dawn);
                if (expected) yes++; else no++;
                if (offer.Contains(card.InstanceId) != expected)
                    wrong.Add($"{p.Cost} {string.Join('+', p.Keywords)} expected {expected}; board {string.Join(',', board.Select(b => b.Name))}; grave {grave}; help {help}; dawn {dawn}");
            }
        }
        output.WriteLine($"{yes} payable, {no} not");
        wrong.Should().BeEmpty();
        yes.Should().BeGreaterThan(300);
        no.Should().BeGreaterThan(300);
    }
}
