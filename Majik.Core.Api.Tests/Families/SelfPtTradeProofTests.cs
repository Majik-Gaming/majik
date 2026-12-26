using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SelfPtTradeProof : WholeLineProof<SelfPtTradeFamily>
{
    internal static (string Cost, int Power, int Toughness) Parts(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        return (parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    public override string PartitionOf(LineReading node) => Parts(node).Power > 0
        ? SelfPtTradeFamily.PowerUp : SelfPtTradeFamily.ToughnessUp;

    private static readonly Lazy<IReadOnlyDictionary<string, CardEntity>> FaceHosts = new(() => FamilyCards.PoolLines()
        .SelectMany(row => row.Card.Faces.Select(face => (face.Name, row.Card)))
        .GroupBy(face => face.Name, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First().Card, StringComparer.Ordinal));

    protected override CardEntity Host(LineReading node)
    {
        var name = node.Self!.StartsWith("This ", StringComparison.OrdinalIgnoreCase) ? "Trade fixture" : node.Self;
        if (node.Rest is null) return new CardEntity { Name = name, TypeLine = "Creature" };
        return FaceHosts.Value.GetValueOrDefault(node.Rest) ?? new CardEntity { Name = name, TypeLine = "Creature" };
    }

    public override void Arrange(LineReading node, Scene scene)
    {
        var (cost, _, _) = Parts(node);
        scene.Facts["payment"] = ManaPayment.Pay(cost, 0, 0).Units;
        scene.Facts["reading"] = node;
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts["reading"]!;
        if (original.Rest != node.Rest) throw new NotSupportedException("The ability must be on the fixture's printed face.");
        var definition = CardDefinition.Creature("Trade fixture", "{1}", 10, 20);
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value[0]);
        var creature = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var ability = creature.Abilities.OfType<ActivatedAbility>().SingleOrDefault();
        var payment = (IReadOnlyList<ManaPayment.Way>)scene.Facts["payment"]!;
        if (ability is not null && node == original)
            await SelfPtTradeProofTests.RefusesOtherMana(game, you, creature, ability, Parts(node).Cost, payment);
        ManaPayment.Add(game, you, payment);
        if (ability is not null) await game.ActivateAsync(you, ability);
        await game.ResolveAsync();
        scene.Facts["creature"] = creature;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var (_, power, toughness) = Parts(node);
        var creature = (Creature)scene.Facts["creature"]!;
        (creature.Power, creature.Toughness).Should().Be((10 + power, 20 + toughness));
        creature.IsTapped.Should().BeFalse();
        scene.You.ManaPool.Total.Should().Be(0);
        ScenarioKit.Unchanged(before, after, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (cost, p, t) = Parts(node);
        LineReading Change(string mana, int power, int toughness) => node with
        {
            Parameters = FormattableString.Invariant($"{mana};{power:+0;-0};{toughness:+0;-0}"),
        };
        yield return Change(cost + "{1}", p, t);
        yield return Change(cost, -p, t);
        yield return Change(cost, p, -t);
        yield return Change(cost, p + Math.Sign(p), t);
        yield return Change(cost, p, t + Math.Sign(t));
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(SelfPtTradeFamily), "family:self-pt-trade", "row:fd626f8ed492", "row:3d1b5ab48531")]
[PlaysFamily("self-pt-trade")]
public sealed partial class SelfPtTradeProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.self-pt-trade";
    private const string PowerUp = SelfPtTradeFamily.PowerUp;
    private const string ToughnessUp = SelfPtTradeFamily.ToughnessUp;
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly SelfPtTradeFamily Family = new();
    private static readonly SelfPtTradeProof Proof = new();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.ThreeSeats));
    private static readonly Lazy<(CardEntity Card, PrintedLine Line, LineReading Reading)[]> Inventory = new(() =>
        [.. FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).Select(hit => (hit.Card, hit.Line, hit.Reading!))]);

    public static TheoryData<string> Cards => Family.Cards();

    public static TheoryData<string, string, string?> Readings()
    {
        var readings = new TheoryData<string, string, string?>();
        foreach (var reading in ProofRunner.For(Proof).Cases.Cast<LineReading>())
            readings.Add(reading.Parameters, reading.Self!, reading.Rest);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = PowerUp)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ToughnessUp)]
    public Task Baseline_TheTypedFrameChangesBothStats(string parameters, string self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Fact]
    public void Inventory_RendersAndCitesEveryLine_AndAgreesWithTheActivatedFrame()
    {
        var inventory = Inventory.Value;
        inventory.Should().HaveCount(48);
        inventory.Select(hit => hit.Card.Name).Distinct().Should().HaveCount(43);
        inventory.Count(hit => Proof.PartitionOf(hit.Reading) == PowerUp).Should().Be(42);
        inventory.Select(hit => hit.Reading.Parameters).Distinct().Should().HaveCount(19);
        foreach (var (card, line, reading) in inventory)
        {
            Family.TryRender(reading).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
            var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _);
            frame.Should().NotBeNull($"{card.Name} line {line.Number}");
            Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(frame);
        }
    }

    [Theory]
    [InlineData("{X}: This creature gets +1/-1 until end of turn.")]
    [InlineData("{T}: This creature gets +1/-1 until end of turn.")]
    [InlineData("{R}, {T}: This creature gets +1/-1 until end of turn.")]
    [InlineData("{R}: Target creature gets +1/-1 until end of turn.")]
    [InlineData("{R}: Enchanted creature gets +1/-1 until end of turn.")]
    [InlineData("{R}: This creature gets +0/-1 until end of turn.")]
    [InlineData("{R}: This creature gets +1/+1 until end of turn.")]
    [InlineData("{R}: This creature gets +X/-X until end of turn.")]
    [InlineData("{R}: This creature gets +1/-1 until end of turn. Activate only as a sorcery.")]
    [InlineData("{R}: This creature gets +1/-1 and gains haste until end of turn.")]
    [InlineData("This creature has “{R}: This creature gets +1/-1 until end of turn.”")]
    [InlineData("Threshold — {R}: This creature gets +1/-1 until end of turn.")]
    [InlineData("Bogus face: {R}: This creature gets +1/-1 until end of turn.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Card("Flowstone Crusher"), line).Should().BeNull();

    [Theory]
    [InlineData("LEVEL 2-3\n2/2\n")]
    [InlineData("Choose one —\n• ")]
    public void ConditionalLinesAreRefused(string prefix)
    {
        const string line = "{R}: This creature gets +1/-1 until end of turn.";
        var card = new CardEntity { Name = "Trade fixture", TypeLine = "Creature", OracleText = prefix + line };
        Family.Read(card, line).Should().BeNull();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string name) => Plays(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(PowerUp)]
    [InlineData(ToughnessUp)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PowerUp)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ToughnessUp)]
    public Task EveryCardUnderAnotherController(string partition) => Proof.Sweep(partition, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(PowerUp)]
    [InlineData(ToughnessUp)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PowerUp)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ToughnessUp)]
    public Task EveryCardInSeatThree(string partition) => Proof.Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(PowerUp)]
    [InlineData(ToughnessUp)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = PowerUp)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ToughnessUp)]
    public Task EveryCardAsACopy(string partition) => Proof.Sweep(partition, Variant.Copy, Plays, output);

    [Theory]
    [InlineData("Flowstone Crusher", false)]
    [InlineData("Flowstone Crusher", true)]
    [InlineData("Tyrranax", false)]
    [InlineData("Tyrranax", true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PowerUp)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ToughnessUp)]
    public async Task TheOldObjectLeavesWithItsPaidActivationPending(string name, bool returns)
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, name);
        var before = Stats(card);
        var reference = card.Ref;
        var line = Family.LinesOf(name).Single();
        await Activate(game, game.Alice, card, line.Reading);
        ScenarioKit.Leave(game, card, ZoneType.Exile);
        if (returns) game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        game.Alice.ManaPool.Total.Should().Be(0);
        game.Services.Stack.GetAll().Should().BeEmpty();
        card.Ref.Should().NotBe(reference);
        card.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Exile);
        Stats(card).Should().Be(before);
    }

    private static CardEntity Card(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    private static (int Power, int Toughness) Stats(Creature card) => (card.Power, card.Toughness);

    private static ActivatedAbility Ability(Creature card, LineReading reading)
    {
        var frame = Family.Define(reading)!.Value[0];
        var ability = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(a => a.Definition == frame).Which;
        ability.Label.Should().Be(Family.TryRender(reading));
        ability.TargetRequests.Should().BeEmpty();
        return ability;
    }

    private static async Task Activate(TestGame game, Player player, Creature card, LineReading reading, int choice = 0)
    {
        var (cost, _, _) = SelfPtTradeProof.Parts(reading);
        ManaPayment.Add(game, player, ManaPayment.Pay(cost, 0, choice).Units);
        (await game.ActivateAsync(player, Ability(card, reading))).Should().BeTrue();
        player.ManaPool.Total.Should().Be(0);
    }

    private static async Task Plays(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var (cost, power, toughness) = SelfPtTradeProof.Parts(line.Reading);
            for (var choice = 0; choice < ManaPayment.Choices(cost); choice++)
            {
                using var game = Table.New(variant);
                var table = Table.Of(game);
                var creature = (Creature)table.Put(name);
                creature.Controller.Should().BeSameAs(table.You);
                var before = Snapshot.Of(game);
                var start = Stats(creature);
                var ability = Ability(creature, line.Reading);
                var exact = ManaPayment.Pay(cost, 0, choice).Units;
                await RefusesOtherMana(game, table.You, creature, ability, cost, exact);
                await Activate(game, table.You, creature, line.Reading, choice);
                Stats(creature).Should().Be(start, "the stack has not resolved");
                game.Services.Stack.GetAll().Should().ContainSingle();
                await game.ResolveAsync();
                creature.IsTapped.Should().BeFalse();
                if (start.Toughness + toughness <= 0)
                    creature.Zone.Should().NotBe(ZoneType.Battlefield, "CR 704.5f");
                else
                    Stats(creature).Should().Be((start.Power + power, start.Toughness + toughness));
                if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
            }
        }
    }

    internal static async Task RefusesOtherMana(TestGame game, Player player, Creature creature, ActivatedAbility ability,
        string cost, IReadOnlyList<ManaPayment.Way> exact)
    {
        var start = Stats(creature);
        foreach (var wrong in ManaPayment.OfTheWrongKind(cost, 0).Select(w => w.Pool)
            .Concat(exact.Count == 0 ? [] : [exact.Take(exact.Count - 1).ToArray()]))
        {
            ManaPayment.Add(game, player, wrong);
            var pool = player.ManaPool;
            (await game.ActivateAsync(player, ability)).Should().BeFalse();
            player.ManaPool.Should().Be(pool);
            game.Services.Stack.GetAll().Should().BeEmpty();
            Stats(creature).Should().Be(start);
            player.EmptyManaPool();
        }
    }
}
