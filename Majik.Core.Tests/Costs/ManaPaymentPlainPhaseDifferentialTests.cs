using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5808, #5862, #5903 — on seeded boards small enough for the search over every source,
/// the plain phase keeps every verdict and the number of sources, never pays more
/// life, damage or energy, and its plan pays when carried out (CR 601.2g-h).
/// Payments of an automatic choice, of named sources that must all be used, and
/// the prompt's list, which asks for one payment through a required source.
/// </summary>
public sealed class ManaPaymentPlainPhaseDifferentialTests(ITestOutputHelper output)
{
    private static readonly string[] Lands = ["Island", "Mountain", "Forest", "Swamp", "Taiga", "Underground Sea"];

    private static readonly string[] Priced =
    [
        "Dimir Signet", "Izzet Signet", "Fire-Lit Thicket", "Graven Cairns", "Sunken Ruins", "Darkwater Catacombs",
        "Mossfire Valley", "Prismatic Lens", "Mana Confluence", "Shivan Reef", "Talisman of Dominance",
        "Gemstone Mine", "Springleaf Drum", "Aether Hub",
    ];

    private static readonly string[] OrderFree =
    [
        "Underground River", "Shivan Reef", "Karplusan Forest", "Adarkar Wastes", "Mana Confluence",
        "Talisman of Dominance", "Sunbaked Canyon", "Ancient Tomb", "Aether Hub",
    ];

    // What stays in the search beside them: filters, an ability that pays life
    // in order (Spire of Industry), an opaque read, a counter.
    private static readonly string[] Beside =
    [
        "Dimir Signet", "Izzet Signet", "Fire-Lit Thicket", "Sunken Ruins", "Spire of Industry",
        "Reflecting Pool", "Gemstone Mine", "Springleaf Drum",
    ];

    private static readonly string[] Costs =
    [
        "{U}", "{U}{U}", "{1}{U}", "{2}{U}{B}", "{3}{R}{G}", "{R}{R}{R}", "{4}{U}", "{6}", "{B}{B}{R}",
        "{U/R}{U}", "{2}{U/B}{U/B}", "{U/P}{U}", "{2}{B/P}{B/P}", "{G}{G}{B}{B}", "{5}{U}", "{1}{G}{U}",
    ];

    // #5903 — an opaque read, a priced read (Crypt of Agadeem), an ability that
    // pays life in order, one another cost may tap, and Channel.
    private static readonly string[] Reads =
    [
        "Reflecting Pool", "Marwyn, the Nurturer", "Crypt of Agadeem", "Spire of Industry",
        "Heritage Druid", "Elvish Mystic", "Dimir Signet", "Izzet Signet",
    ];

    private enum Mode { Automatic, NamedAllUsed, ListWitness }

    private enum Family { Priced, OrderFree, Reads }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    public async Task OnSeededSmallBoards_ThePlainPhase_AgreesWithTheSearchOverEverySource(int modeNumber, int familyNumber)
    {
        var mode = (Mode)modeNumber;
        var family = (Family)familyNumber;
        var random = new System.Random((family switch { Family.Priced => 5808, Family.OrderFree => 5862, _ => 5903 }) + modeNumber);
        var disagreements = new List<string>();
        var cheaper = new List<string>();
        var paid = 0;
        var plainBoards = 0;

        for (var board = 0; board < 200; board++)
        {
            var names = family switch
            {
                Family.Priced => Board(random),
                Family.OrderFree => OrderFreeBoard(random),
                _ => ReadsBoard(random),
            };
            var channel = family == Family.Reads && random.Next(2) == 0;
            var costText = Costs[random.Next(Costs.Length)];
            var life = random.Next(1, 6);
            var energy = random.Next(2);
            var keep = random.Next(3) == 0;

            using var game = new TestGame(new(Life: life));
            var alice = game.Alice;
            var sources = new List<ICard>();
            foreach (var name in names)
                sources.Add(name == "Gemstone Mine" ? await game.EnterAsync(alice, name) : game.Place(alice, name));
            if (names.Contains("Crypt of Agadeem"))
                for (var i = random.Next(1, 5); i > 0; i--) game.Place(alice, "Walking Corpse", Majik.Core.Zones.ZoneType.Graveyard);
            if (channel)
            {
                var permission = new ManaPaymentPermission(alice, "Channel", ManaCost.Parse("C"), 1);
                alice.GrantManaPaymentPermission(permission);
                sources.Add(permission);
            }
            if (names.Contains("Springleaf Drum")) game.Place(alice, "Grizzly Bears");
            if (energy > 0) alice.GainEnergy(energy);
            var resolver = new ManaPaymentResolver(game.Services.Effects);

            var cost = ManaCost.Parse(costText);
            var splits = cost.PhyrexianPips.Count == 0 ? [Array.Empty<ManaColor>()] : cost.PhyrexianSplits().ToArray();
            var split = splits[random.Next(splits.Length)];
            var reserved = 2 * split.Count;
            var plain = split.Count == 0 ? cost.PayPhyrexian(Array.Empty<ManaColor>()) : cost.PayPhyrexian(split);

            using var scope = game.Game.EnterScope();
            var options = sources.Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
                    .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, alice))
                    .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: plain.MaximumManaPayment))
                    .ToList())
                .Where(group => group.Count > 0).ToList();
            if (options.Count == 0) continue;
            var required = mode == Mode.ListWitness ? random.Next(options.Count) : -1;

            List<IManaAbility>? Search() => ManaPaymentResolver.FindOrderedPayment(alice.ManaPool, options, plain, null,
                everySource: mode == Mode.NamedAllUsed, required: required, manual: mode != Mode.Automatic,
                keepLastLife: keep, reservedLife: reserved);

            List<IManaAbility>? expected;
            using (ManaPaymentResolver.WithoutPlainPhase()) expected = Search();
            ManaPaymentResolver.ResetSearchStates();
            var actual = Search();
            if (ManaPaymentResolver.PlainPhaseStatesTotal > 0) plainBoards++;

            var label = $"board {board} {mode}: {costText} life {life} energy {energy} keep {keep} reserved {reserved} "
                + $"required {required} [{string.Join(", ", names)}]{(channel ? " + Channel" : "")}";
            if ((expected is null) != (actual is null))
            {
                disagreements.Add($"{label}: before {(expected is null ? "no" : "yes")}, now {(actual is null ? "no" : "yes")}");
                continue;
            }
            if (actual is null) continue;
            paid++;

            static (int Life, int Damage, int Energy) Price(IEnumerable<IManaAbility> steps) => (
                steps.Sum(a => a.ExtraCost is { DamageToController: 0 } p ? p.Life : 0),
                steps.Sum(a => a.ExtraCost?.DamageToController ?? 0),
                steps.Sum(a => a.ExtraCost?.Energy ?? 0));
            var was = Price(expected!);
            var now = Price(actual);
            // The prompt's list takes the first payment it finds, of any size.
            if (mode != Mode.ListWitness)
            {
                var order = (now.Life + now.Damage, now.Energy).CompareTo((was.Life + was.Damage, was.Energy));
                if (actual.Count != expected!.Count || order > 0)
                    disagreements.Add($"{label}: before {expected.Count} sources {was}, now {actual.Count} sources {now}");
                else if (order < 0) cheaper.Add($"{label}: before {was}, now {now}");
            }
            if (mode == Mode.NamedAllUsed && actual.Select(a => a.Source).Distinct().Count() != options.Count)
                disagreements.Add($"{label}: not every named source is used");
            if (mode == Mode.ListWitness && actual.All(a => !ReferenceEquals(a.Source, options[required][0].Source)))
                disagreements.Add($"{label}: the required source is not used");

            foreach (var step in actual)
            {
                if (await resolver.TryProduceAsync(step, alice, null, default, () => { }) is null)
                    disagreements.Add($"{label}: {((ICard)step.Source).Name} refused to activate");
            }
            if (!alice.ManaPool.CanPay(plain)) disagreements.Add($"{label}: the plan does not pay");
        }

        output.WriteLine($"{mode} {family}: {paid} of 200 boards paid, {plainBoards} with a plain phase, {cheaper.Count} cheaper");
        foreach (var line in cheaper) output.WriteLine(line);
        disagreements.Should().BeEmpty();
        paid.Should().BeInRange(20, 180, "the seeds cover both verdicts");
        plainBoards.Should().BeGreaterThan(50);
    }

    /// <summary>At most seven sources and Channel: mostly ones that cost life
    /// or damage, beside one or two of #5903's shapes.</summary>
    private static List<string> ReadsBoard(System.Random random)
    {
        var names = new List<string>();
        var free = random.Next(1, 5);
        for (var i = 0; i < free; i++) names.Add(OrderFree[random.Next(OrderFree.Length)]);
        var beside = random.Next(1, 3);
        for (var i = 0; i < beside; i++) names.Add(Reads[random.Next(Reads.Length)]);
        if (random.Next(2) == 0) names.Add(Lands[random.Next(Lands.Length)]);
        // A legendary permanent is placed once (CR 704.5j).
        return names.Where((name, at) => name != "Marwyn, the Nurturer" || names.IndexOf(name) == at)
            .OrderBy(_ => random.Next()).ToList();
    }

    /// <summary>At most seven sources, mostly ones that cost life, damage or
    /// energy, beside one or two searched in order.</summary>
    private static List<string> OrderFreeBoard(System.Random random)
    {
        var names = new List<string>();
        var free = random.Next(2, 5);
        for (var i = 0; i < free; i++) names.Add(OrderFree[random.Next(OrderFree.Length)]);
        var beside = random.Next(1, 3);
        for (var i = 0; i < beside; i++) names.Add(Beside[random.Next(Beside.Length)]);
        if (random.Next(2) == 0) names.Add(Lands[random.Next(Lands.Length)]);
        return names.OrderBy(_ => random.Next()).ToList();
    }

    /// <summary>At most seven sources: plain lands and sources with a price, a
    /// counter, a tap choice or a cost in life, damage or energy.</summary>
    private static List<string> Board(System.Random random)
    {
        var names = new List<string>();
        var plain = random.Next(1, 5);
        for (var i = 0; i < plain; i++) names.Add(Lands[random.Next(Lands.Length)]);
        var priced = random.Next(1, 4);
        for (var i = 0; i < priced; i++) names.Add(Priced[random.Next(Priced.Length)]);
        return names.OrderBy(_ => random.Next()).ToList();
    }
}
