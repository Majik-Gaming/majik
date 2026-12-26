using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Fight with a red creature so black and matching colors separate the two rules.</summary>
public sealed class ColorEvasionProof : WholeLineProof<ColorEvasionFamily>
{
    private const string HostName = "Color Evasion Creature";
    private const string Offered = "offered blockers";
    private static readonly string[] Blockers = ["Walking Corpse", "Hill Giant", "Grizzly Bears", "Memnite"];

    public override string PartitionOf(LineReading node) => node.Parameters;

    protected override CardEntity Host(LineReading node) =>
        new() { Name = HostName, TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene)
    {
        foreach (var name in Blockers) scene.Game.Place(scene.Game.Bob, name);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(HostName, "{R}", 3, 4);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) definition.WithAbility(ability);
        var game = scene.Game;
        var attacker = game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        attacker.ClearSummoningSickness();
        var defenders = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        var legal = defenders.Where(blocker => CheckOffer(game, game.Bob, attacker, blocker)).ToArray();
        scene.Facts[Offered] = legal.Select(blocker => blocker.Name).ToArray();
        await Fight(game, scene.You, game.Bob, attacker, legal[0], mayBlock: true);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts[Offered].Should().BeOfType<string[]>().Which.Should().BeEquivalentTo(
            node.Parameters == "fear" ? ["Walking Corpse", "Memnite"] : new[] { "Hill Giant", "Memnite" });

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = node.Parameters == "fear" ? "intimidate" : "fear" };
    }

    internal static async Task PlayNamed(string name, Variant variant, bool artifact = false, bool omitLine = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var attacker = table.Put(name);
        OtherLines.SilenceOwnEvents(game);
        var marker = MarkerOf(name);
        if (omitLine) FamilyAudit.RemoveKeyword(game, attacker, marker);
        else
        {
            var keywords = StateSnapshotter.KeywordsWithOrigins(attacker, viewer: null);
            keywords.Enforced.Should().Contain(marker);
            keywords.Unproven.Should().NotContain(marker);
        }
        var blocker = artifact
            ? (Permanent)game.Place(table.Foe, "Memnite")
            : game.Place(table.Foe, new Creature("Colorless Blocker", "{0}", 0, 5));
        var before = Snapshot.Of(game);
        await Fight(game, table.You, table.Foe, attacker, blocker, mayBlock: artifact);
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 1);
    }

    private static string MarkerOf(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ColorEvasionFamily();
        return PrintedLines.Of(card).Single(line => family.WouldClaim(card, line)).Text;
    }

    internal static bool CheckOffer(TestGame game, Player defender, Permanent attacker, Permanent blocker)
    {
        var effects = game.Services.Effects;
        var mayBlock = CombatDeclarationRules.LegalBlocks([attacker], [blocker], effects)
            .GetValueOrDefault(blocker, []).Contains(attacker);
        var plan = new BlockPlan([new(blocker, attacker)]);
        var request = new BlockRequest(defender, [attacker], [blocker], effects);
        (request.Check(plan) is null).Should().Be(mayBlock, "the declaration must match the live offer");
        request.Repair(plan).Blockers.Should().HaveCount(mayBlock ? 1 : 0);
        return mayBlock;
    }

    internal static async Task Fight(
        TestGame game, Player controller, Player defender, Permanent attacker, Permanent blocker, bool mayBlock)
    {
        CheckOffer(game, defender, attacker, blocker).Should().Be(mayBlock);
        var result = await KeywordLines.Fight(game, controller, defender, [attacker], mayBlock ? [(blocker, attacker)] : []);
        result.Attacked(attacker).Should().BeTrue();
        result.Blocked(blocker, attacker).Should().Be(mayBlock);
        if (!mayBlock) result.DealtBy(attacker, defender).Should().BeGreaterThan(0);
    }
}

[Trait("Category", "Guard")]
[CatalogOwner(6124, "family:color-evasion")]
[PlaysFamily("color-evasion")]
public sealed class ColorEvasionLinesInAGameTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await ColorEvasionProof.PlayNamed(name, Variant.Plain);
        await ColorEvasionProof.PlayNamed(name, Variant.Plain, artifact: true);
    }, containedFaults: true);

    private const string FamilyId = "line.color-evasion";
    private static readonly ColorEvasionFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Family.PlayedCards()) data.Add(name);
        return data;
    }

    [Theory]
    [InlineData("fear")]
    [InlineData("intimidate")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "fear")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "intimidate")]
    public Task PrintedReading_FollowsItsBlockingRule(string partition) =>
        ProofRunner.For(new ColorEvasionProof()).Baseline(new LineReading(Family.Name, partition));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimedCard_RestrictsRealBlocks(string name)
    {
        await ColorEvasionProof.PlayNamed(name, Variant.Plain);
        await ColorEvasionProof.PlayNamed(name, Variant.Plain, artifact: true);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData("fear")]
    [InlineData("intimidate")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "fear")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "intimidate")]
    public Task ControlChange(string partition) => Sweep(partition, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData("fear")]
    [InlineData("intimidate")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "fear")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "intimidate")]
    public Task ThreeSeats(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData("fear")]
    [InlineData("intimidate")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "fear")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "intimidate")]
    public Task Copy(string partition) => Sweep(partition, Variant.Copy);

    private Task Sweep(string partition, Variant variant) =>
        new ColorEvasionProof().Sweep(partition, variant,
            (name, cell) => ColorEvasionProof.PlayNamed(name, cell), output,
            (name, cell) => ColorEvasionProof.PlayNamed(name, cell, omitLine: true));

    [Theory]
    [InlineData("Severed Legion", true)]
    [InlineData("Accursed Spirit", false)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "fear")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "intimidate")]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Accursed Spirit", "Intimidate")]
    public async Task TheLiveColorsAndArtifactTypeDetermineBlocks(string name, bool usesBlack)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var attacker = table.Put(name);
        var blocker = (Permanent)game.Place(table.Foe, "Hill Giant");
        var effects = game.Services.Effects;
        var red = ColorEffects.BecomesColors(attacker, [ManaColor.Red]);
        var black = ColorEffects.BecomesColors(blocker, [ManaColor.Black]);
        var artifact = TypeEffects.AddType(blocker, CardType.Artifact);
        Offers().Should().BeFalse();
        effects.Register(red);
        Offers().Should().Be(!usesBlack);
        effects.Register(black);
        Offers().Should().Be(usesBlack);
        effects.Unregister(black);
        effects.Unregister(red);
        Offers().Should().BeFalse();
        effects.Register(artifact);
        await ColorEvasionProof.Fight(game, table.You, table.Foe, attacker, blocker, mayBlock: true);

        bool Offers() => ColorEvasionProof.CheckOffer(game, table.Foe, attacker, blocker);
    }

    [Theory]
    [InlineData("Severed Legion", "fear")]
    [InlineData("Accursed Spirit", "intimidate")]
    public void StandaloneColorEvasionHasAnExactPrintedReader(string cardName, string parameter)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(cardName)!;
        var line = PrintedLines.Of(card).Single(printed => printed.Text.Equals(parameter, StringComparison.OrdinalIgnoreCase));
        FamilyRegistry.LineFamilies.Where(family => family.WouldClaim(card, line))
            .Should().ContainSingle().Which.Name.Should().Be("color-evasion");
    }
}
