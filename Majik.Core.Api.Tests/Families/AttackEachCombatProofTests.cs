using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.AttackEachCombatInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackEachCombatProof : WholeLineProof<AttackEachCombatFamily>
{
    protected override CardEntity Host(LineReading node) => new() { Name = "Fixture Goblin", TypeLine = "Creature — Goblin" };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Creature(Host(node).Name, "{R}", 1, 1);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!) definition.WithAbility(ability);
        var card = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        card.ClearSummoningSickness();
        var request = Request(game, game.Alice);
        scene.Facts["omission"] = request.Check(CombatPlan.None);
        scene.Facts["declaration"] = request.Check(Attack(card, game.Bob));
        scene.Facts["repaired"] = request.Repair(CombatPlan.None).Attackers;
        scene.Facts["card"] = card;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.NotNull(scene.Facts["omission"]);
        Assert.Null(scene.Facts["declaration"]);
        var repaired = Assert.IsAssignableFrom<IReadOnlyList<AttackerDeclaration>>(scene.Facts["repaired"]);
        Assert.Same(scene.Facts["card"], Assert.Single(repaired).Attacker);
        Assert.Same(scene.Game.Bob, Assert.Single(repaired).DefendingPlayerOrPlaneswalker);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) => [node with { Parameters = "other" }];
}

[Trait("Category", "Guard")]
[CatalogOwner(typeof(AttackEachCombatFamily))]
[PlaysFamily(AttackEachCombatFamily.FamilyName)]
public sealed class AttackEachCombatProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + AttackEachCombatFamily.FamilyName;
    private const string Sentence = "This creature attacks each combat if able.";
    private const string Citation = "family:attack-each-combat(this)";
    private static readonly AttackEachCombatFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline_TheDefinitionRequiresTheAttack()
    {
        var proof = new AttackEachCombatProof();
        await ProofRunner.For(proof).Baseline(Assert.Single(proof.PoolReadings));
    }

    public static TheoryData<string> Cards() => Family.Cards();

    public static WholeCards.IPlaysLine LineGame =>
        WholeCards.CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task ThePrintedCardRequiresTheAttack(string name) => Plays(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public void LastKnownInformation() => new AttackEachCombatInAGameTests().ACreatureThatLeavesHasNoRequirementUntilItsNewObjectQualifies();

    private Task Sweep(Variant variant) =>
        new AttackEachCombatProof().Sweep("", variant, (card, cell) => Plays(card, cell), output,
            (card, cell) => Plays(card, cell, omitLine: true));

    private static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var card = table.Put(name);
        if (omitLine) FamilyAudit.RemoveKeyword(game, card, CombatAbilities.AttacksEachCombat);
        else Assert.Single(card.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == CombatAbilities.AttacksEachCombat);
        if (variant == Variant.ThreeSeats)
        {
            Assert.Equal(0, Request(game, game.Alice).RequirementsToObey);
            game.SetTurn(table.You);
        }
        Required(Request(game, table.You), card, table.Foe);
        return Task.CompletedTask;
    }

    [Fact]
    public void ReaderRoundTripsExactlyTheSingleFaceCreatureLine()
    {
        var pool = FamilyCards.PoolLines();
        var hits = pool.SelectMany(row => row.Lines.Select(line => Family.Read(row.Card, line.RecordText)))
            .OfType<LineReading>().ToArray();
        Assert.Equal(53, hits.Length);
        var reading = Assert.Single(hits.Distinct());
        Assert.Equal(new LineReading(Family.Name, "this"), reading);
        var goblin = EmbeddedCardRepository.Shared.GetByName("Crazed Goblin");
        Assert.Equal(reading, Family.Read(goblin, $"  {Sentence} (Reminder text.)  "));
        var carnage = Assert.Single(pool, row => row.Card.Name == "Carnage, Crimson Chaos");
        Assert.Contains(carnage.Lines, line => line.Text.Contains(Sentence.TrimEnd('.'), StringComparison.Ordinal));
        Assert.All(carnage.Lines, line => Assert.Null(Family.Read(carnage.Card, line.RecordText)));
        Assert.Equal(Sentence, Family.TryRender(reading));
        Assert.Equal(Citation, Family.Cite(reading));
        Assert.Equal(reading, Family.Uncite(Citation));
        Assert.Null(Family.Uncite("family:attack-each-combat(other)"));
        Assert.Null(Family.Define(reading with { Parameters = "other" }));
        Assert.False(KeywordNames.TryCanonical(CombatAbilities.AttacksEachCombat, out _));
        Assert.Throws<NotSupportedException>(() =>
        {
            using var game = new TestGame();
            DefinitionBuild.Build(CardDefinition.Creature("Fixture Goblin", "{R}", 1, 1).WithKeyword("Unrecognised marker"), game.Alice);
        });
    }

    [Theory]
    [InlineData("Enchantment", Sentence)]
    [InlineData("Creature // Creature", Sentence)]
    [InlineData("Creature", "Other creatures have ‘This creature attacks each combat if able.’")]
    [InlineData("Creature", "This creature attacks this turn if able.")]
    [InlineData("Creature", "This creature attacks each combat if able unless its controller pays {1}.")]
    [InlineData("Creature", "Enchanted creature attacks each combat if able.")]
    [InlineData("Creature", "This creature attacks that player each combat if able.")]
    [InlineData("Creature", "This creature attacks or blocks each combat if able.")]
    [InlineData("Creature", Sentence + " Draw a card.")]
    public void OtherInstructionsAreOutsideTheFamily(string type, string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = type }, text));

    [Theory]
    [InlineData("Mishra's Juggernaut")]
    [InlineData(null)]
    [InlineData("Ulamog's Crusher")]
    [InlineData("Phyrexian Juggernaut")]
    public void RebindingEitherBuildRouteLeavesOneIntrinsicMarker(string? name)
    {
        using var game = new TestGame();
        var row = name is null
            ? new CardEntity { Name = "Fixture Juggernaut", TypeLine = "Artifact Creature — Juggernaut", OracleText = Sentence }
            : EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = name is null
            ? game.Place(game.Alice, new Creature(row.Name, "{4}", 4, 4))
            : Table.Of(game).Put(name);
        if (name is null || !GeneratedCardInventory.Contains(name))
        {
            KeywordBinder.Bind(card, row, game.Alice, game.Services.Effects);
            KeywordBinder.Bind(card, row, game.Alice, game.Services.Effects);
        }
        Assert.Single(card.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == CombatAbilities.AttacksEachCombat);
    }

    [Theory]
    [InlineData("Ashen Monstrosity")]
    [InlineData("Berserkers of Blood Ridge")]
    [InlineData("Bloodrock Cyclops")]
    [InlineData("Crazed Goblin")]
    [InlineData("Flameborn Hellion")]
    [InlineData("Frontline Rebel")]
    [InlineData("Goblin Brigand")]
    [InlineData("Impetuous Sunchaser")]
    [InlineData("Mishra's Juggernaut")]
    [InlineData("Monstrous Carabid")]
    [InlineData("Phyrexian Juggernaut")]
    [InlineData("Reckless Brute")]
    [InlineData("Riot Piker")]
    [InlineData("Rubblebelt Recluse")]
    [InlineData("Tattermunge Maniac")]
    [InlineData("Urborg Drake")]
    [InlineData("Utvara Scalper")]
    [InlineData("Valley Dasher")]
    public void EveryExpectedUnlockIsPlayableWithACompleteRecord(string name)
    {
        var record = CardRecords.All[name];
        Assert.Contains(record.Lines, line => line.Line == 0 && line.IsProved);
        Assert.All(record.Lines, line => Assert.True(line.IsProved, $"{name} line {line.Line}"));
        var attack = Assert.Single(record.Lines, line => line.Text == Sentence);
        Assert.Equal(Citation, Assert.Single(attack.ProvedBy));
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared));
    }
}
