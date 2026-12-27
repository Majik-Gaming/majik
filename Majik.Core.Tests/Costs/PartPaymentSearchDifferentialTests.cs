using System.Text;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5985 step 2 — the search (<see cref="PartPaymentSearch"/>) against a check
/// of every choice: on random boards, the same verdict as trying every set of
/// objects, each assigned to a keyword it could pay with (CR 702.51a, 702.66a,
/// 702.126a), through the real payments (<see cref="TotalCostPaymentKind.Build"/>,
/// <see cref="TotalCostPayments.Rests"/>, the cast's spend) and the one mana
/// resolver (CR 601.2g-h). Costs with hybrid, Phyrexian and {C} symbols, mana
/// spent as any colour, delve, other object costs of the same cast, mana that
/// taps or sacrifices another permanent. A set the search names must pay, and
/// must have no attacker or mana source in it that the cast can do without.
/// </summary>
[Trait("NotAGuard", "plays its own boards in real games")]
public sealed class PartPaymentSearchDifferentialTests
{
    private static readonly string[] Prices =
    [
        "{3}{W}", "{2}{R}{R}", "{1}{G}{W}", "{4}{G}", "{2}{W/U}{R}", "{2/W}{2/W}{1}", "{C}{2}{G}", "{1}{W/P}{B}",
        "{5}", "{W}{U}{B}{R}{G}", "{G/W}{G/W}{2}", "{2}{C}", "{4}{R}{G}",
    ];

    private static readonly string[] Creatures =
    [
        "Savannah Lions", "Grizzly Bears", "Raging Goblin", "Llanowar Elves", "Avacyn's Pilgrim", "Watchwolf",
        "Court Homunculus", "Ornithopter", "Memnite", "Elvish Mystic", "Birds of Paradise", "Savannah Lions", "Grizzly Bears",
    ];

    private static readonly string[] Others =
    [
        "Springleaf Drum", "Mind Stone", "Sol Ring", "Ashnod's Altar", "Lotus Bloom", "Forest", "Mountain", "Plains", "Forest",
        "Boros Signet", "Heritage Druid", "Holdout Settlement", "Ornithopter", "Memnite",
    ];

    private static readonly string[] Graveyard = ["Opt", "Shock", "Forest", "Grizzly Bears", "Savannah Lions"];

    private static readonly string[] Pools = ["", "", "{C}", "{G}", "{W}{R}", "{C}{C}", "{R}"];

    private sealed record Board(
        int Seed, string Price, string[] Keywords, bool AnyColour, bool Sacrifices, string[] Battlefield, string[] Graveyard, string Pool)
    {
        public override string ToString() =>
            $"seed {Seed}: {string.Join('+', Keywords)} {Price}{(AnyColour ? " any-colour" : "")}{(Sacrifices ? " sacrifice-a-creature" : "")} "
            + $"board [{string.Join(", ", Battlefield)}] graveyard [{string.Join(", ", Graveyard)}] pool {Pool}";
    }

    private static Board RandomBoard(int seed)
    {
        var random = new System.Random(seed);
        string Pick(string[] from) => from[random.Next(from.Length)];
        var keywords = random.Next(8) switch
        {
            0 => new[] { "Convoke", "Improvise" },
            1 => new[] { "Convoke", "Delve" },
            2 => new[] { "Improvise" },
            3 => new[] { "Delve" },
            4 => new[] { "Convoke", "Improvise", "Delve" },
            _ => new[] { "Convoke" },
        };
        var battlefield = Enumerable.Range(0, random.Next(1, 8)).Select(_ => Pick(random.Next(3) == 0 ? Others : Creatures)).ToList();
        // The two sources the resolver finds hard stay few on a board (#6080).
        if (random.Next(12) == 0) battlefield.Add("Phyrexian Altar");
        return new Board(seed, Pick(Prices), keywords, AnyColour: random.Next(6) == 0, Sacrifices: random.Next(7) == 0,
            [.. battlefield], keywords.Contains("Delve") ? [.. Enumerable.Range(0, random.Next(0, 5)).Select(_ => Pick(Graveyard))] : [],
            Pick(Pools));
    }

    private sealed record Built(TestGame Game, Card Spell, TotalCost Total, ManaAvailability Mana, Player Caster);

    private static Built Build(Board board)
    {
        var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = new Creature("Test Spell", board.Price, 3, 3);
        spell.ChangeOwner(game.Alice);
        foreach (var keyword in board.Keywords) spell.AddAbility(new KeywordAbility(keyword, spell, game.Alice));
        game.Place(game.Alice, spell, ZoneType.Hand);
        foreach (var name in board.Battlefield) game.Place(game.Alice, name);
        foreach (var name in board.Graveyard) game.Place(game.Alice, name, ZoneType.Graveyard);
        if (board.Pool.Length > 0) game.AddMana(game.Alice, board.Pool);

        IReadOnlyList<IAdditionalCost>? additional = board.Sacrifices ? [new SacrificeACreatureAdditionalCost()] : null;
        var total = TotalCost.ForCast(spell, game.Alice, game.Players, additional: additional, spendAsAnyColor: board.AnyColour);
        var mana = new ManaAvailability(PaymentContext.For(game.Alice));
        return new Built(game, spell, total, mana, game.Alice);
    }

    private static ManaCost Matched(TotalCost total, ManaCost rest) =>
        total.SpendAsAnyColor ? rest.WithColoredFoldedToGeneric() : rest;

    /// <summary>The real payment of one assignment of objects to keywords: each
    /// keyword's payment, each object paying for one mana in turn, then any rest
    /// the mana pays with those objects set aside.</summary>
    private static bool Pays(Built b, IReadOnlyList<(ICard Card, TotalCostPaymentKind Kind)> assignment)
    {
        var parts = new List<IPaysPartOfTotal>();
        foreach (var kind in TotalCostPayments.Kinds)
        {
            var chosen = assignment.Where(a => a.Kind == kind).Select(a => a.Card).ToList();
            if (chosen.Count > 0) parts.Add(kind.Build(b.Spell, chosen));
        }
        var left = b.Total.Mana;
        foreach (var part in parts)
        {
            if (part.ManaPaid(left) != part.PaidWith.Count) return false;
            left = part.PayPartOf(left);
        }
        var paid = b.Total.PaidWith(parts);
        return TotalCostPayments.Rests(b.Total.Mana, parts)
            .Any(rest => b.Mana.CanPayWithAnySource(Matched(b.Total, rest), paid.Spend, b.Spell) == ManaAffordability.Payable);
    }

    /// <summary>Every way of choosing objects and a keyword each could pay with.</summary>
    private static bool AnyWayPays(Built b)
    {
        var kinds = TotalCostPayments.KindsOn(b.Spell);
        var options = new List<(ICard Card, TotalCostPaymentKind[] Kinds)>();
        var seen = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var kind in kinds)
            foreach (var card in kind.Candidates(b.Spell, b.Caster))
                if (seen.Add(card))
                    options.Add((card, kinds.Where(k => k.Candidates(b.Spell, b.Caster).Contains(card, ReferenceEqualityComparer.Instance)).ToArray()));
        return Walk(0, []);

        bool Walk(int at, List<(ICard, TotalCostPaymentKind)> chosen)
        {
            if (at == options.Count) return Pays(b, chosen);
            if (Walk(at + 1, chosen)) return true;
            foreach (var kind in options[at].Kinds)
            {
                chosen.Add((options[at].Card, kind));
                var found = Walk(at + 1, chosen);
                chosen.RemoveAt(chosen.Count - 1);
                if (found) return true;
            }
            return false;
        }
    }

    private static IReadOnlyList<(ICard Card, TotalCostPaymentKind Kind)>? Recommended(Built b)
    {
        var kinds = TotalCostPayments.KindsOn(b.Spell);
        return Search(b).RecommendByKind()?.Select(r => (r.Card, kinds[r.Kind])).ToList();
    }

    private static PartPaymentSearch Search(Built b)
    {
        var kinds = TotalCostPayments.KindsOn(b.Spell);
        return TotalCostPayments.SearchFor(b.Spell, b.Caster, b.Total.Mana, b.Total, b.Total.Spend, [], kinds, null, b.Mana);
    }

    [Fact]
    public void SharedEnergyAndSummoningSickness_AgreeWithEveryChoice()
    {
        foreach (var price in new[] { "{G}{G}", "{G}{W}", "{1}{W}{G}", "{G/W}{G/W}", "{C}{1}", "{W/P}{G}" })
        foreach (var energy in new[] { 0, 1, 2 })
        for (var mask = 0; mask < 8; mask++)
        {
            var board = new Board(mask, price, ["Convoke", "Improvise"], false, false,
                ["Grizzly Bears", "Grizzly Bears", "Court Homunculus"], [], "");
            var b = Build(board);
            using var game = b.Game;
            if (energy > 0) b.Caster.GainEnergy(energy);
            var creatures = b.Caster.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
            for (var i = 0; i < creatures.Length; i++)
            {
                var creature = creatures[i];
                creature.HasSummoningSickness = (mask & (1 << i)) != 0;
                creature.AddAbility(new ManaAbility(creature, b.Caster, ManaCost.Parse(i == 0 ? "{G}" : "{W}"),
                    canActivateCheck: null, additionalCostPayer: ManaAbilityCosts.PayEnergy(1)));
            }
            var expected = AnyWayPays(b);
            Search(b).Exists().Should().Be(expected, $"{board}, energy {energy}");
            var recommended = Recommended(b);
            (recommended is not null).Should().Be(expected, $"{board}, energy {energy}");
            if (recommended is not null) Pays(b, recommended).Should().BeTrue($"{board}, energy {energy}");
        }
    }

    [Theory]
    [InlineData(0, 250)]
    [InlineData(1000, 250)]
    [InlineData(2000, 250)]
    [InlineData(3000, 250)]
    [InlineData(4000, 250)]
    [InlineData(5000, 250)]
    public void TheSearch_AgreesWithEveryChoice_OnRandomBoards(int first, int boards)
    {
        var failures = new StringBuilder();
        var named = 0;
        var yes = 0;
        var needed = 0;
        var refused = 0;
        for (var seed = first; seed < first + boards; seed++)
        {
            var board = RandomBoard(seed);
            var b = Build(board);
            using var _ = b.Game;
            var expected = AnyWayPays(b);
            // The offer itself (the cast's dry run), where nothing else of the cast
            // differs. Where convoke meets a hybrid symbol it is announced first
            // (CR 601.2b): the cast is offered when some way to announce them is paid.
            if (!board.AnyColour && !board.Sacrifices && !board.Price.Contains("/P"))
            {
                var offered = new OfferDryRun(b.Game.Context(b.Game.Alice), b.Game.Services.Effects).WhyNotCast(b.Spell, null, null) is null;
                var announces = board.Keywords.Contains("Convoke") && ConvokeAdditionalCost.AvailableCreatures(b.Caster).Count > 0;
                var announced = !announces ? expected : ManaCost.Parse(board.Price).HybridResolutions().Select(r => r.ToBraceString()).Distinct()
                    .Any(price =>
                    {
                        var plain = Build(board with { Price = price });
                        using var __ = plain.Game;
                        return AnyWayPays(plain);
                    });
                if (offered != announced) failures.AppendLine($"offered {offered}, every choice says {announced}: {board}");
            }
            var search = Search(b);
            var actual = search.Exists();
            if (expected != actual)
            {
                failures.AppendLine($"verdict {actual}, every choice says {expected}: {board}");
                continue;
            }
            var recommended = Recommended(b);
            if ((recommended is not null) != expected)
            {
                failures.AppendLine($"recommendation {(recommended is null ? "none" : "a set")}, every choice says {expected}: {board}");
                continue;
            }
            if (!expected)
            {
                refused++;
                continue;
            }
            yes++;
            if (b.Mana.CanPayWithAnySource(Matched(b.Total, b.Total.Mana), b.Total.Spend, b.Spell) != ManaAffordability.Payable) needed++;
            if (!Pays(b, recommended!))
            {
                failures.AppendLine($"the recommended set does not pay: {board}: {string.Join(", ", recommended!.Select(r => r.Card.Name))}");
                continue;
            }
            named++;
            // No attacker or mana source in the set that the cast can do without.
            foreach (var member in recommended!.Where(r => r.Card is Permanent { Zone: ZoneType.Battlefield } p && TotalCostPayments.TapRank(p) > 0))
            {
                var without = recommended!.Where(r => !ReferenceEquals(r.Card, member.Card)).ToList();
                if (Pays(b, without))
                    failures.AppendLine($"{member.Card.Name} could be left out of the recommended set: {board}");
            }
        }

        failures.ToString().Should().BeEmpty();
        named.Should().Be(yes);
        needed.Should().BeGreaterThan(boards / 10, "the boards must include casts that only objects can pay");
        refused.Should().BeGreaterThan(boards / 10, "the boards must include casts nothing can pay");
    }
}
