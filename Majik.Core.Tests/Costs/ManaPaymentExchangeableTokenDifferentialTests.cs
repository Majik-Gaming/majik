using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// The named payments of <see cref="ManaPaymentExchangeableTokenDifferentialTests"/>. They are the
/// slowest rows, and a class of their own so that xunit runs them beside the others (CI leg time).
/// </summary>
public sealed class ManaPaymentExchangeableTokenNamedDifferentialTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task CountingEqualTokensAgreesForANamedPayment(int seed) =>
        ManaPaymentExchangeableTokenDifferentialTests.AgreesAsync(output, "named", seed);
}

/// <summary>
/// CR 601.2g, 605.3a, 613 — on small seeded boards whose reads change as tokens
/// leave, the search that counts equal tokens gives the verdict and the plan of
/// the search over each token, and that plan pays when carried out.
/// Some tokens carry something of their own, so that a wrong match would show.
/// </summary>
public sealed class ManaPaymentExchangeableTokenDifferentialTests(ITestOutputHelper output)
{
    private static readonly string[] Readers =
        ["Whisperer of the Wilds", "Ilysian Caryatid", "Mox Opal", "Spire of Industry", "Bloom Tender", "Sanctum Weaver", "Power Land", "Power Land"];
    private static readonly string[] Outlets =
        ["Phyrexian Tower", "Krark-Clan Ironworks", "Springleaf Drum", "Gruul Signet", "Chromatic Star", "Karplusan Forest", "Forest", "Forest"];
    private static readonly string[] Witnesses =
        ["Glitters", "Glitters", "Shivan Dragon", "Hill Giant", "Goldspan Dragon", "Master of Etherium", "Omnath, Locus of Mana"];
    private static readonly string[] Marks = ["counter", "tapped", "ensoul", "owner", "sick", "effect"];
    private static readonly string[] Costs =
        ["{3}", "{4}", "{5}", "{6}", "{G}{G}", "{2}{G}", "{2}{G}{G}{G}", "{3}{G}{G}", "{1}{R}{G}", "{3}{U}", "{2}{B}{B}", "{4}{G}", "{U/R}{2}{G}", "{7}"];

    internal sealed record Spec(string[] Tokens, string[] Cards, string Cost)
    {
        public override string ToString() => $"{Cost} [{string.Join(", ", Tokens)} | {string.Join(", ", Cards)}]";
    }

    private static Spec Board(System.Random random)
    {
        string Pick(string[] from) => from[random.Next(from.Length)];
        var kind = random.Next(4) == 0 ? "Spawn" : "Treasure";
        var tokens = Enumerable.Range(0, random.Next(2, 5))
            .Select(_ => random.Next(4) == 0 ? $"{kind}+{Pick(Marks)}" : kind).ToArray();
        var cards = new List<string> { Pick(Readers), Pick(Witnesses) };
        if (random.Next(3) == 0) cards.Add(Pick(Readers));
        for (var i = random.Next(0, 3); i > 0; i--) cards.Add(Pick(Outlets));
        return new(tokens, cards.OrderBy(_ => random.Next()).ToArray(), Pick(Costs));
    }

    private static List<ICard> Place(TestGame game, Spec spec)
    {
        var you = game.Alice;
        var placed = new List<ICard>();
        foreach (var name in spec.Cards)
        {
            if (name == "Power Land")
            {
                var land = new Land("Power Land");
                land.AddAbility(ManaAbility.ForManaAndTap(land, you, ManaCost.Parse("GGG"), ManaCost.Parse("1"),
                    ManaRead.Controls(land, ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4))));
                placed.Add(game.Place(you, land));
                continue;
            }
            if (name == "Glitters")
            {
                var bear = (Permanent)game.Place(you, "Grizzly Bears");
                ((Permanent)game.Place(you, "All That Glitters")).AttachTo(bear);
                continue;
            }
            var card = game.Place(you, name);
            (card as Permanent)?.ClearSummoningSickness();
            placed.Add(card);
        }
        foreach (var name in spec.Tokens)
        {
            Permanent token = name.StartsWith("Spawn", StringComparison.Ordinal)
                ? TokenFactory.CreateEldraziSpawn(you, game.Services.Zones) : TokenFactory.CreateTreasure(you, game.Services.Zones);
            token.ClearSummoningSickness();
            switch (name.Split('+').ElementAtOrDefault(1))
            {
                case "counter": CountersService.Add(token, CounterType.PlusOnePlusOne); break;
                case "tapped": token.Tap(); break;
                case "ensoul": ((Permanent)game.Place(you, "Ensoul Artifact")).AttachTo(token); break;
                case "owner": token.Owner = game.Bob; break;
                case "sick": token.HasSummoningSickness = true; break;
                case "effect": game.Services.Effects.Register(PtEffects.BecomesPtUntilEndOfTurn(token, 5, 5)); break;
            }
            placed.Add(token);
        }
        return placed;
    }

    private static List<IReadOnlyList<IManaAbility>> Options(TestGame game, IEnumerable<ICard> sources, ManaCost cost) => sources
        .Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
            .Where(ability => ManaPaymentResolver.CouldActivateInSequence(ability, game.Alice))
            .SelectMany(ability => ProjectedManaAbility.For(ability, null, includeFeeders: true, demand: cost.MaximumManaPayment)).ToList())
        .Where(group => group.Count > 0).ToList();

    [Theory]
    [InlineData("automatic", 0)]
    [InlineData("automatic", 1)]
    [InlineData("offer", 0)]
    [InlineData("offer", 1)]
    public Task CountingEqualTokensAgreesWithSearchingEachToken(string mode, int seed) => AgreesAsync(output, mode, seed);

    internal static async Task AgreesAsync(ITestOutputHelper output, string mode, int seed)
    {
        const int boards = 500;
        var random = new System.Random(350622529 + seed * 31 + mode.Length);
        var problems = new List<string>();
        int paid = 0, fewer = 0;
        long before = 0, after = 0;
        for (var board = 0; board < boards; board++)
        {
            var spec = Board(random);
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var sources = Place(game, spec);
            var cost = ManaCost.Parse(spec.Cost);
            using var scope = game.Game.EnterScope();
            // A named payment lists some of the sources and must use them all.
            var used = mode == "named" ? sources.Where(_ => random.Next(4) != 0).ToList() : sources;
            var options = Options(game, used, cost);
            if (options.Count == 0) continue;
            var required = mode == "offer" ? random.Next(options.Count) : -1;
            List<IManaAbility>? Search() => ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, options, cost, null,
                everySource: mode == "named", required, manual: mode != "automatic", keepLastLife: false, reservedLife: 0);

            List<IManaAbility>? expected;
            ManaPaymentResolver.ResetSearchStates();
            using (ManaPaymentResolver.WithoutTokenIdentity()) expected = Search();
            var each = ManaPaymentResolver.OrderedSearchStatesTotal;
            bool payable;
            using (ManaPaymentResolver.WithoutGrouping()) payable = Search() is not null;
            ManaPaymentResolver.ResetSearchStates();
            var actual = Search();
            var counted = ManaPaymentResolver.OrderedSearchStatesTotal;
            before += each;
            after += counted;
            if (counted < each) fewer++;

            var label = $"{mode} {seed}/{board} {spec} required {required}";
            if (payable != actual is not null || expected is null != actual is null)
            {
                problems.Add($"{label}: ungrouped {payable}, each {expected is not null}, counted {actual is not null}");
                continue;
            }
            if (actual is null) continue;
            paid++;
            if (mode != "offer" && Rank(actual).CompareTo(Rank(expected!)) != 0)
                problems.Add($"{label}: rank {Rank(expected!)} became {Rank(actual)}");
            if (!actual.Select(Told).SequenceEqual(expected!.Select(Told))) problems.Add($"{label}: another plan");
            var resolver = new ManaPaymentResolver(game.Services.Effects);
            foreach (var step in actual)
                if (await resolver.TryProduceAsync(step, game.Alice, null, default, () => { }) is null)
                    problems.Add($"{label}: {((ICard)step.Source).Name} refused to activate");
            if (!game.Alice.ManaPool.CanPay(cost)) problems.Add($"{label}: the plan does not pay");
        }
        output.WriteLine($"{mode} {seed}: {boards} boards, {paid} paid, {fewer} with fewer states, {before} -> {after} states");
        problems.Should().BeEmpty();
        paid.Should().BeInRange(boards / 10, boards * 9 / 10, "the seeds cover both verdicts");
        fewer.Should().BeGreaterThan(boards / 20);

        static string Told(IManaAbility step) => $"{((Card)step.Source).InstanceId} "
            + string.Concat(ProjectedManaAbility.UnitsOf(step).Select(unit => unit.Color));

        static (int Steps, int Life) Rank(List<IManaAbility> plan) => (plan.Count,
            plan.Sum(step => step.ExtraCost is { } price ? price.Life + price.DamageToController : 0));
    }

    // The question answered by the game itself: activate in every order, on a
    // board built again for each order, and ask the pool after each activation.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TheVerdictIsThatOfActivatingInEveryOrder(int seed)
    {
        const int boards = 100;
        var random = new System.Random(9000 + seed);
        var problems = new List<string>();
        int payable = 0, orders = 0, tried = 0;
        while (tried < boards)
        {
            var spec = Board(random);
            // A source that chooses an object to tap or sacrifice needs an answer here, so the
            // Tower is used only where the witness is the one creature. Master of Etherium's
            // power is a callback, which a payment does not count again after a token leaves.
            var oneCreature = !spec.Cards.Any(name => name is "Whisperer of the Wilds" or "Ilysian Caryatid" or "Bloom Tender" or "Sanctum Weaver")
                && !spec.Tokens.Any(name => name.StartsWith("Spawn", StringComparison.Ordinal) || name.EndsWith("ensoul", StringComparison.Ordinal))
                && spec.Cards.Count(name => name == "Phyrexian Tower") == 1;
            if (spec.Tokens.Length > 3 || spec.Cards.Length > 4 || spec.Cards.Contains("Phyrexian Tower") && !oneCreature
                || spec.Cards.Any(name => name is "Springleaf Drum" or "Krark-Clan Ironworks" or "Master of Etherium")) continue;
            tried++;
            var cost = ManaCost.Parse(spec.Cost);
            bool found;
            using (var game = new TestGame())
            {
                game.SetTurn(game.Alice);
                var sources = Place(game, spec);
                using var scope = game.Game.EnterScope();
                found = ManaPaymentResolver.FindOrderedPayment(game.Alice.ManaPool, Options(game, sources, cost), cost, null,
                    everySource: false, required: -1, manual: false, keepLastLife: false, reservedLife: 0) is not null;
            }
            var seen = new HashSet<string>();
            var live = await PaysFrom([]);
            if (live) payable++;
            if (live != found) problems.Add($"{seed}/{tried} {spec}: activating {live}, search {found}");

            async Task<bool> PaysFrom((int Source, int Ability)[] prefix)
            {
                using var game = new TestGame();
                game.SetTurn(game.Alice);
                var sources = Place(game, spec);
                using var scope = game.Game.EnterScope();
                var resolver = new ManaPaymentResolver(game.Services.Effects);
                foreach (var (at, index) in prefix)
                {
                    var ability = Payment.AbilitiesOf(sources[at], game.Services.Effects).ElementAtOrDefault(index);
                    if (ability is null || !ability.CanActivate()
                        || await resolver.TryProduceAsync(ability, game.Alice, null, default, () => { }) is null) return false;
                }
                orders++;
                if (game.Alice.ManaPool.CanPay(cost)) return true;
                var position = string.Join(',', sources.Select(s => $"{s.Zone}{(s as Permanent)?.IsTapped}"))
                    + string.Join(',', game.Alice.ManaPool.Units.Select(unit => unit.Color).Order());
                if (!seen.Add(position)) return false;
                var next = sources.SelectMany((source, at) => Payment.AbilitiesOf(source, game.Services.Effects)
                    .Select((ability, index) => (at, index, ability)))
                    // Mana of a type the cost does not name is the same to it as {W}.
                    .Where(step => step.ability.CanActivate() && !(((ICard)step.ability.Source).Name == "Treasure"
                        && (step.index == 1 && !spec.Cost.Contains('U') || step.index == 2 && !spec.Cost.Contains('B'))))
                    .Select(step => (step.at, step.index)).ToArray();
                foreach (var step in next)
                    if (await PaysFrom([.. prefix, step])) return true;
                return false;
            }
        }
        output.WriteLine($"{seed}: {boards} boards, {payable} payable, {orders} live positions");
        problems.Should().BeEmpty();
        payable.Should().BeInRange(1, boards - 1);
    }
}
