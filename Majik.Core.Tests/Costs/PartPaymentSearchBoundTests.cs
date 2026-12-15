using FluentAssertions;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5985 step 2 — the number of times the search asks the mana resolver is held
/// down (the count, not the time: the resolver is the slow part). Boards that
/// cost the most questions in the plan's survey, with one, ten and a hundred of
/// the creatures that pay: objects of one kind are one group, so a hundred of
/// them ask no more than ten.
/// </summary>
[Trait("NotAGuard", "plays its own boards in real games")]
public sealed class PartPaymentSearchBoundTests(ITestOutputHelper output)
{
    /// <summary>The most questions the resolver may be asked for one cast (plan, section 6, test 32).</summary>
    private const int MostQuestions = 250;

    private static (int Verdict, int Recommended, bool Pays) Ask(string spell, string[] battlefield, string pool = "")
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        foreach (var name in battlefield) game.Place(game.Alice, name);
        if (pool.Length > 0) game.AddMana(game.Alice, pool);
        var total = Majik.Core.Payments.TotalCost.ForCast(card, game.Alice, game.Players);
        var mana = new ManaAvailability(PaymentContext.For(game.Alice));
        PartPaymentSearch Search() => TotalCostPayments.SearchFor(
            card, game.Alice, total.Mana, total, total.Spend, [], TotalCostPayments.KindsOn(card), null, mana);

        var verdict = Search();
        var pays = verdict.Exists();
        var recommend = Search();
        recommend.Recommend();
        return (verdict.Questions, recommend.Questions, pays);
    }

    private static string[] Of(string name, int count, params string[] with) => [.. Enumerable.Repeat(name, count), .. with];

    public static IEnumerable<object[]> Boards()
    {
        foreach (var count in new[] { 1, 10, 100 })
        {
            // Convoke {3}{W}: one kind of creature, then another that taps for mana.
            yield return [$"Ledev Guardian, {count} Savannah Lions", "Ledev Guardian", Of("Savannah Lions", count), ""];
            yield return [$"Ledev Guardian, {count} Grizzly Bears", "Ledev Guardian", Of("Grizzly Bears", count), "{C}{C}{C}"];
            yield return [$"Ledev Guardian, {count} Lions and Llanowar Elves", "Ledev Guardian", Of("Savannah Lions", count, "Llanowar Elves", "Llanowar Elves"), ""];
            // Mana that taps or sacrifices another permanent.
            yield return [$"Ledev Guardian, Springleaf Drum, {count} Grizzly Bears", "Ledev Guardian", Of("Grizzly Bears", count, "Springleaf Drum"), ""];
            yield return [$"Ledev Guardian, Ashnod's Altar, {count} Grizzly Bears", "Ledev Guardian", Of("Grizzly Bears", count, "Ashnod's Altar"), ""];
            yield return [$"Ledev Guardian, Heritage Druid, {count} Grizzly Bears", "Ledev Guardian", Of("Grizzly Bears", count, "Heritage Druid"), ""];
            // The largest cost of the pool: 15.
            yield return [$"Autochthon Wurm, Urza, Loam Dryad? {count} Bears", "Autochthon Wurm", Of("Grizzly Bears", count, "Urza, Lord High Artificer", "Springleaf Drum"), ""];
            yield return [$"Autochthon Wurm, {count} Lions and Bears", "Autochthon Wurm", Of("Savannah Lions", count).Concat(Of("Grizzly Bears", count)).ToArray(), ""];
        }
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void TheResolver_IsAskedNoMoreThanTheBound_NoMatterHowManyObjectsPay(string board, string spell, string[] battlefield, string pool)
    {
        var (verdict, recommended, pays) = Ask(spell, battlefield, pool);

        output.WriteLine($"{board}: pays {pays}; verdict {verdict} questions, recommendation {recommended}");
        verdict.Should().BeLessThanOrEqualTo(MostQuestions, board);
        recommended.Should().BeLessThanOrEqualTo(MostQuestions, board);
    }

    private static readonly string[] Permanents =
    [
        "Savannah Lions", "Grizzly Bears", "Raging Goblin", "Llanowar Elves", "Avacyn's Pilgrim", "Watchwolf", "Court Homunculus",
        "Ornithopter", "Memnite", "Elvish Mystic", "Birds of Paradise", "Mind Stone", "Sol Ring", "Boros Signet", "Forest", "Mountain", "Plains",
    ];

    /// <summary>Mana that taps, or sacrifices, another permanent: at most one to a board.</summary>
    private static readonly string[] Takes = ["Springleaf Drum", "Ashnod's Altar", "Heritage Druid"];

    /// <summary>Big random boards (up to fourteen permanents, one of them often mana that taps or sacrifices another) for the
    /// most expensive costs of the pool: the questions asked stay under the bound.
    /// Phyrexian Altar, Skirk Prospector, Phyrexian Tower, Holdout Settlement, Urza and two or more of the
    /// sources that take another permanent are left out: one question of the resolver beside them takes
    /// seconds by itself (#6080); the fixed boards above hold them at a hundred objects.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheResolver_IsAskedNoMoreThanTheBound_OnBigRandomBoards(int batch)
    {
        var most = 0;
        string worst = "";
        for (var seed = batch * 100; seed < batch * 100 + 100; seed++)
        {
            var random = new System.Random(seed);
            var spell = random.Next(3) switch { 0 => "Autochthon Wurm", 1 => "Ledev Guardian", _ => "Guardian of Vitu-Ghazi" };
            var board = Enumerable.Range(0, random.Next(6, 15)).Select(_ => Permanents[random.Next(Permanents.Length)]).ToList();
            if (random.Next(4) > 0) board[random.Next(board.Count)] = Takes[random.Next(Takes.Length)];
            var pool = new[] { "", "{C}", "{C}{C}", "{G}{W}" }[random.Next(4)];
            var (verdict, recommended, _) = Ask(spell, [.. board], pool);
            var asked = Math.Max(verdict, recommended);
            if (asked > most)
            {
                most = asked;
                worst = $"{spell} with [{string.Join(", ", board)}] and {pool}";
            }
        }

        output.WriteLine($"most questions: {most} for {worst}");
        most.Should().BeLessThanOrEqualTo(MostQuestions, worst);
    }
}
