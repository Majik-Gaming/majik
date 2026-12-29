using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.WholeCards;
using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The mana a cost of the line is paid with: the lands that pay it, and lands of the same number that cannot
/// (CR 107.4c, 107.4e, 107.4h).</summary>
internal static partial class RegenerationCosts
{
    private static readonly IReadOnlyDictionary<string, string> Basic = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["W"] = "Plains", ["U"] = "Island", ["B"] = "Swamp", ["R"] = "Mountain", ["G"] = "Forest",
    };

    [GeneratedRegex(@"\{([^}]+)\}")]
    private static partial Regex Symbol();

    public static IReadOnlyList<string> Symbols(string cost) => [.. Symbol().Matches(cost).Select(m => m.Groups[1].Value)];

    public static bool IsSpecial(string cost) =>
        Symbols(cost).Any(s => s is "S" or "C" || s.Contains('/', StringComparison.Ordinal));

    /// <summary>One way of paying for each half of a hybrid symbol; one way for a cost without one.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Ways(string cost)
    {
        var symbols = Symbols(cost);
        var halves = symbols.Any(s => s.Contains('/', StringComparison.Ordinal)) ? 2 : 1;
        return [.. Enumerable.Range(0, halves).Select(half => (IReadOnlyList<string>)[.. symbols.SelectMany(s => Lands(s, half))])];
    }

    private static IEnumerable<string> Lands(string symbol, int half) =>
        int.TryParse(symbol, NumberStyles.None, CultureInfo.InvariantCulture, out var generic)
            ? Enumerable.Repeat("Wastes", generic)
            : symbol switch
            {
                "C" => ["Wastes"],
                "S" => ["Snow-Covered Swamp"],
                _ => [Basic[symbol.Split('/')[half % symbol.Split('/').Length]]],
            };

    /// <summary>As many lands as the cost asks for, none of which can pay its most demanding symbol; for a cost of generic
    /// symbols only, one land too few.</summary>
    public static IReadOnlyList<string> NearMiss(string cost)
    {
        var symbols = Symbols(cost);
        var count = Ways(cost)[0].Count;
        if (symbols.Contains("S")) return [.. Enumerable.Repeat("Swamp", count)];
        if (symbols.Contains("C")) return [.. Enumerable.Repeat("Forest", count)];
        if (symbols.All(s => char.IsDigit(s[0]))) return [.. Enumerable.Repeat("Wastes", count - 1)];
        var other = new[] { "R", "U", "W", "G", "B" }.First(color => !cost.Contains(color, StringComparison.Ordinal));
        return [.. Enumerable.Repeat(Basic[other], count)];
    }
}

/// <summary>
/// The proof of <see cref="RegenerateSelfFamily"/> (line-shape proof design 4.5): the reading's ability on a card that
/// prints it, first with mana that cannot pay it, then with exactly the mana that can (once for each half of a hybrid
/// symbol), and then a destroy. Each activation is one shield (CR 701.19a), so the creature is left tapped with one shield
/// fewer than it was given.
/// </summary>
public class RegenerateSelfLineProof : WholeLineProof<RegenerateSelfFamily>
{
    // Prefer a card that can stay on the battlefield on its own, then one that builds its ability from text.
    private static readonly Lazy<IReadOnlyDictionary<LineReading, string>> Exemplars = new(() =>
    {
        var family = new RegenerateSelfFamily();
        return FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, Reading: family.Read(c.Card, l.RecordText))))
            .Where(candidate => candidate.Reading is not null)
            .GroupBy(candidate => candidate.Reading!, candidate => candidate.Card)
            .ToDictionary(group => group.Key, group => group
                .OrderByDescending(c => int.TryParse(c.Toughness, out var toughness) && toughness > 0)
                .ThenByDescending(c => !EmbeddedCardRepository.HasFactory(c.Name))
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .First().Name);
    });

    public override string PartitionOf(LineReading node) =>
        RegenerationCosts.IsSpecial(node.Parameters) ? RegenerateSelfFamily.Special : RegenerateSelfFamily.Plain;

    protected override CardEntity Host(LineReading node) =>
        new() { Name = node.Rest ?? "Fixture Skeleton", TypeLine = "Creature — Skeleton" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var (game, you) = (scene.Game, scene.You);
        var creature = (Creature)game.Place(you, CardThatPrints(node));
        // Arrange a creature that survives the first state-based check (CR 704.5f).
        // Variable printed toughness is separate proof work (#3846).
        if (creature.Toughness < 1)
        {
            using var scope = game.Game.EnterScope();
            CountersService.Add(creature, CounterType.PlusOnePlusOne, 1 - creature.Toughness);
        }
        scene.Facts["creature"] = creature;
        scene.Facts["printed regeneration"] = Frame(node);
        scene.Facts["near"] = RegenerationCosts.NearMiss(node.Parameters).Select(land => (Permanent)game.Place(you, land)).ToList();
        scene.Facts["ways"] = RegenerationCosts.Ways(node.Parameters);
    }

    internal static string CardThatPrints(LineReading node) => Exemplars.Value[node];

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var creature = (Permanent)scene.Facts["creature"]!;
        var near = (List<Permanent>)scene.Facts["near"]!;
        var line = Family.TryRender(node)!;
        // The card's own ability where it prints this very line; a mutant's is bound from its line, as a text card binds it.
        var frame = Frame(node);
        var original = (ActivatedAbilityDef)scene.Facts["printed regeneration"]!;
        var printed = creature.Abilities.OfType<ActivatedAbility>().SingleOrDefault(a => a.Definition == original);
        if (printed is not null && (omitLine || printed.Definition != frame)) creature.RemoveAbility(printed);
        ActivatedAbility? ability = null;
        if (!omitLine)
        {
            ability = printed?.Definition == frame ? printed : frame.Bind(creature, you, line);
            if (!ReferenceEquals(ability, printed)) creature.AddAbility(ability);
        }

        scene.Facts["near refused"] = ability is null || !await game.ActivateAsync(you, ability);
        await game.ResolveAsync();
        foreach (var land in near.Where(l => !l.IsTapped)) land.Tap();

        var paid = new List<Permanent>();
        var activations = new List<bool>();
        foreach (var way in (IReadOnlyList<IReadOnlyList<string>>)scene.Facts["ways"]!)
        {
            paid.AddRange(way.Select(land => (Permanent)game.Place(you, land)));
            activations.Add(ability is not null && await game.ActivateAsync(you, ability));
            await game.ResolveAsync();
        }

        scene.Facts["paid"] = paid;
        scene.Facts["activations"] = activations;
        Destroy(game, you, creature);
        await game.ResolveAsync();
    }

    private ActivatedAbilityDef Frame(LineReading node) =>
        Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(Family.TryRender(node)!, Host(node), out _)!;

    public static void Destroy(TestGame game, Player controller, Permanent creature) =>
        game.PushSpell(controller, game.Game.CreateCard(controller, "Shock"),
            new Effect("Destroy target creature.", resolution => OracleSpellBinder.MoveToGraveyardAsync(creature, resolution)));

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var creature = (Creature)scene.Facts["creature"]!;
        var activations = (List<bool>)scene.Facts["activations"]!;

        ((bool)scene.Facts["near refused"]!).Should().BeTrue("mana that cannot pay the cost does not (CR 107.4)");
        activations.Should().OnlyContain(done => done, "each way of paying the cost pays it");
        creature.Zone.Should().Be(ZoneType.Battlefield, "the shield replaced the destruction (CR 701.19a, 614.8)");
        creature.IsTapped.Should().BeTrue();
        creature.Damage.Should().Be(0);
        creature.RegenerationShieldCount.Should().Be(activations.Count - 1, "one shield was used");
        ((List<Permanent>)scene.Facts["paid"]!).Should().OnlyContain(land => land.IsTapped, "the whole cost was paid with all of it");
        scene.You.ManaPool.Total.Should().Be(0);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var symbols = RegenerationCosts.Symbols(node.Parameters);
        string Cost(IEnumerable<string> parts) => string.Concat(parts.Select(p => "{" + p + "}"));
        for (var i = 0; i < symbols.Count; i++)
        {
            var changed = symbols[i] switch
            {
                "W" => "U", "U" => "B", "B" => "G", "R" => "G", "G" => "B", "C" or "S" => "1",
                var s when s.Contains('/', StringComparison.Ordinal) => s.Split('/')[0],
                var n => (int.Parse(n, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture),
            };
            yield return node with { Parameters = Cost(symbols.Select((s, at) => at == i ? changed : s)) };
        }

        yield return node with { Parameters = node.Parameters + "{1}" };
    }
}

/// <summary>
/// The cells of <see cref="RegenerateSelfFamily"/>, each a real game with printed cards: the baseline plays every reading the pool
/// prints; control change, three seats, copy and the object leaving before resolution are sweeps of every card of each partition;
/// the replacement cell has a card of each. <see cref="RegenerationShieldsInAGameTests"/> holds the rules of the shield itself, and
/// <see cref="FamilyProofGuardTests"/> audits the family with every other.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(RegenerateSelfFamily),
    "row:101348383e7b", "row:f4bbe66dee6c", "row:81ae17281c14", "row:c48c5432c51e", "row:b385e6ea76e4",
    "row:d7ef087c8da2", "row:dcceb440d723", "row:ac7d1186ebe5", "row:df5946763e0a")]
[PlaysFamily("regenerate-self")]
public sealed class RegenerateSelfLineProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    private const string F = "line.regenerate-self";
    private const string Plain = RegenerateSelfFamily.Plain;
    private const string Special = RegenerateSelfFamily.Special;

    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open item. They
    /// are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("regenerate-self");

    private static RegenerateSelfLineProof Proof() => new();

    private static ActivatedAbility Ability(Permanent card, string name, string text)
    {
        var line = LineText.Bare(text);
        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, Card(name), out _);
        frame.Should().NotBeNull($"{name}: {text} is read by the activated frame");
        var ability = card.Abilities.OfType<ActivatedAbility>().Single(a => a.Definition == frame);
        ability.Label.Should().Be(line, $"{name}'s activation shows its cost and effect");
        return ability;
    }

    // CR 704.5f — a card with no printed toughness (Mortivore counts the creature cards in graveyards) would die as a 0/0
    // with no creature card to count.
    private static void FillGraveyard(TestGame game, Player you, string name)
    {
        if (!int.TryParse(Card(name).Toughness, out _)) game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
    }

    /// <summary>The per-card game: the card comes to you as the scenario says, each of its lines is paid for and resolves, and it
    /// is destroyed once. It stays, tapped, with one shield fewer.</summary>
    private static async Task Plays(string name, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, lines) = (table.You, Family.LinesOf(name));
        FillGraveyard(game, you, name);
        var card = table.Put(name);
        // Tapping to regenerate can also fire a targeted life gain (CR 701.19a, 603.2).
        var tapsForLife = card.Abilities.OfType<TriggeredAbility>().Select(ability => ability.Definition)
            .SingleOrDefault(frame => frame is { When: TriggerDef.BecomesTapped,
                Effect: EffectDef.GainLife { Who: Drawers.Target, Amount: QuantityDef.Fixed } });
        var foe = table.Foe;
        var foeLife = foe.LifeTotal;
        var before = Snapshot.Of(game);
        card.Controller.Should().BeSameAs(you);

        foreach (var line in lines)
        {
            var ability = Ability(card, name, line.Text);
            var paid = RegenerationCosts.Ways(line.Parameters)[0].Select(land => (Permanent)game.Place(you, land)).ToList();
            (await game.ActivateAsync(you, ability)).Should().BeTrue($"{name}: {line.Text}");
            await game.ResolveAsync();
            paid.Should().OnlyContain(land => land.IsTapped);
        }

        card.RegenerationShieldCount.Should().Be(lines.Count);
        if (tapsForLife is not null) game.Script(you).QueueTargets([foe]);
        RegenerateSelfLineProof.Destroy(game, you, card);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield, $"{name} is regenerated (CR 701.19a)");
        card.IsTapped.Should().BeTrue();
        card.RegenerationShieldCount.Should().Be(lines.Count - 1);
        var gain = tapsForLife?.Effect is EffectDef.GainLife { Amount: QuantityDef.Fixed amount } ? amount.Value : 0;
        if (tapsForLife is not null) foe.LifeTotal.Should().Be(foeLife + gain);
        // Design 4.6, CR 102.3: at three seats you sit third and only the named opponent can gain.
        if (variant == Variant.ThreeSeats)
        {
            var expected = before with { Seats = [before[0] with { Life = before[0].Life + gain }, before[1], before[2]] };
            ScenarioKit.Unchanged(expected, Snapshot.Of(game), 0, 1);
        }
    }

    /// <summary>CR 400.7, 113.7a: the card is exiled and returned with its ability on the stack. The ability resolves and the
    /// returned object, a new one, has no shield.</summary>
    private static async Task LeavesAndReturns(string name, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, line) = (table.You, Family.LinesOf(name)[0]);
        FillGraveyard(game, you, name);
        var card = table.Put(name);
        var paid = RegenerationCosts.Ways(line.Parameters)[0].Select(land => (Permanent)game.Place(you, land)).ToList();
        (await game.ActivateAsync(you, Ability(card, name, line.Text))).Should().BeTrue(name);

        var triggers = game.Services.Triggers;
        var mark = triggers.PendingCount;
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield);
            // Keep a creature whose cast had X alive after the return so the destroy spell can test its shield.
            if (card is Creature && card.GetEffectiveToughness() == 0 && card.ManaCostValue.HasX)
                game.Place(you, "Glorious Anthem");
        }

        // What the card does on leaving and entering is its other lines' proof, as for a card these games put straight onto the
        // battlefield.
        triggers.Withdraw(triggers.QueuedSince(mark));
        await game.ResolveAsync();

        card.RegenerationShieldCount.Should().Be(0, $"{name} is a new object (CR 400.7)");
        RegenerateSelfLineProof.Destroy(game, you, card);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    public static TheoryData<string, string, string?> Readings()
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>())
            data.Add(reading.Parameters, reading.Self!, reading.Rest);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Plain)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Special)]
    public async Task Baseline_EveryReadingMakesAShield_PaidForByExactlyItsCost(string cost, string self, string? name) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading("regenerate-self", cost, self, name));

    [Fact]
    public void ExemplarLookups_AfterTheFirst_DoNotAllocate()
    {
        var readings = Proof().PoolReadings.ToArray();
        void LookUpAll()
        {
            foreach (var reading in readings)
                _ = RegenerateSelfLineProof.CardThatPrints(reading);
        }
        _ = RegenerateSelfLineProof.CardThatPrints(readings[0]);

        // The first lookup of the other readings happens once, so it gets a budget far under a pool read.
        var before = GC.GetAllocatedBytesForCurrentThread();
        LookUpAll();
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(4096,
            "one lookup should have built the whole exemplar map");

        AllocationMeasurement.MeasureBytes(LookUpAll).AtMost(0, "repeat lookups should only read the map");
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Plain)]
    [InlineData(Special)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Plain)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Special)]
    public Task ControlChange_EveryCard_ControlledByAPlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Plain)]
    [InlineData(Special)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Plain)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Special)]
    public Task ThreeSeats_EveryCard_AtThreeSeats(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Plain)]
    [InlineData(Special)]
    [ProvesFamily(F, Scenario.Copy, Partition = Plain)]
    [ProvesFamily(F, Scenario.Copy, Partition = Special)]
    public Task Copy_EveryCard_AsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Plain)]
    [InlineData(Special)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Plain)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Special)]
    public Task LastKnownInformation_EveryCard_ExiledAndReturned_HasNoShield(string partition) =>
        Proof().Sweep(partition, Variant.Plain, LeavesAndReturns, output);

    // CR 614.8, 616.1: the destruction is replaced, so there is nothing for Rest in Peace to replace.
    [Theory]
    [InlineData("Drudge Skeletons")]
    [InlineData("Rimebound Dead")]
    [ProvesFamily(F, Scenario.Replacement, Partition = Plain)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Special)]
    public async Task Replacement_WithRestInPeace_TheShieldReplacesTheDestruction(string name)
    {
        using var scene = new Scene();
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.GraveyardReplacement);
        var card = (Permanent)game.Place(game.Alice, name);
        var line = Family.LinesOf(name).Should().ContainSingle().Which;
        foreach (var land in RegenerationCosts.Ways(line.Parameters)[0]) game.Place(game.Alice, land);
        (await game.ActivateAsync(game.Alice, Ability(card, name, line.Text))).Should().BeTrue();
        await game.ResolveAsync();

        RegenerateSelfLineProof.Destroy(game, game.Alice, card);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsTapped.Should().BeTrue();
        game.Alice.Zones.Exile.GetCards().Should().NotContain(card);
    }

    // ── The reader (design 6.2) ─────────────────────────────────────────

    private static CardEntity Card(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    [Theory]
    [InlineData("Drudge Skeletons", "{B}: Regenerate target creature.")]
    [InlineData("Drudge Skeletons", "{B}: Regenerate enchanted creature.")]
    [InlineData("Drudge Skeletons", "{B}: Regenerate this artifact.")]
    [InlineData("Drudge Skeletons", "{B}, {T}: Regenerate this creature.")]
    [InlineData("Drudge Skeletons", "{T}: Regenerate this creature.")]
    [InlineData("Drudge Skeletons", "Threshold — {B}: Regenerate this creature.")]
    [InlineData("Drudge Skeletons", "{B}: Regenerate this creature. Activate only as a sorcery.")]
    [InlineData("Null Champion", "{B}: Regenerate this creature.")]   // a level band (CR 711)
    public void TheFamily_DoesNotRead(string card, string line) => Family.Reads(Card(card), line).Should().BeFalse();

    [Theory]
    [InlineData("Drudge Skeletons", "{B}: Regenerate this creature.", "{B}", "this creature")]
    [InlineData("Drudge Skeletons", "{B}: Regenerate this creature. (The next time this creature would be destroyed this turn, instead tap it.)",
        "{B}", "this creature")]
    [InlineData("Eron the Relentless", "{R}{R}{R}: Regenerate Eron.", "{R}{R}{R}", "~", "Eron")]
    [InlineData("Ink-Eyes, Servant of Oni", "{1}{B}: Regenerate Ink-Eyes.", "{1}{B}", "~", "Ink-Eyes")]
    [InlineData("Cromat", "{B}{G}: Regenerate Cromat.", "{B}{G}", "~", "Cromat")]
    [InlineData("Odious Trow", "{1}{B/G}: Regenerate this creature.", "{1}{B/G}", "this creature")]
    public void TheFamily_ReadsTheCostAsPrinted(string card, string line, string cost, string self, string? name = null) =>
        Family.Read(Card(card), line).Should().Be(new LineReading("regenerate-self", cost, self, name));

    [Fact]
    public void EveryPoolReading_RendersBackAsTheLineItWasReadFrom()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null).ToList();

        lines.Should().HaveCountGreaterThan(100);
        lines.Should().AllSatisfy(x => LineText.Prints(Family.TryRender(x.Reading!)!, x.RecordText, x.Card).Should().BeTrue(x.Card.Name));
    }

    [Fact]
    public void EveryPoolReading_DefinesTheSameAbilityAsTheActivatedFrame()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.Text, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(line => line.Reading is not null).ToList();

        lines.Should().HaveCountGreaterThan(100);
        foreach (var (card, text, reading) in lines)
        {
            var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(LineText.Bare(text), card, out _);
            frame.Should().NotBeNull($"{card.Name}: {text} is read by the activated frame");
            var abilities = Family.Define(reading!);
            abilities.Should().NotBeNull($"{card.Name}: {text} has a definition form");
            abilities!.Value.Should().ContainSingle($"{card.Name}: {text} is an activated ability")
                .Which.Should().Be(frame, $"{card.Name}: {text} defines the same costs, targets, effect and timing");
        }
    }
}
