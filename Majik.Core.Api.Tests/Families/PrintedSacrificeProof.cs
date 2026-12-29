using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PrintedSacrificeProof : WholeLineProof<PrintedSacrificeCostFamily>
{
    private const string Fixture = "Sacrifice Fixture";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Sorcery", Layout = "normal", ManaCost = "{U}",
        OracleText = Family.TryRender(node),
    };

    internal static string Fodder(string noun) => noun == "a permanent" ? "Forest" : "Memnite";

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["payment"] = scene.Game.Place(scene.You, Fodder(node.Parameters));
        scene.Game.AddMana(scene.You, "{U}");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var spell = MakeSpell(scene.Game, node, omitLine);
        Assert.True(await scene.Game.CastAsync(scene.You, spell));
        await scene.Game.ResolveAsync();
    }

    internal static Card MakeSpell(TestGame game, LineReading reading, bool omitLine = false)
    {
        var builder = CardDefinition.Sorcery(Fixture, "{U}");
        if (!omitLine)
            foreach (var ability in new PrintedSacrificeCostFamily().Define(reading)!.Value)
                builder.WithAbility(ability);
        builder.Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)));
        return game.Place(game.Alice, (Card)DefinitionBuild.Build(builder.Build(), game.Alice), ZoneType.Hand);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var payment = Assert.IsAssignableFrom<Permanent>(scene.Facts["payment"]);
        Assert.Equal(ZoneType.Graveyard, payment.Zone);
        Assert.Equal(before[0].Library - 1, after[0].Library);
        Assert.True(scene.You.ManaPool.IsEmpty);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters + " or pay {2}" };
        yield return node with { Parameters = "two creatures" };
        yield return node with { Parameters = "any number of permanents" };
    }
}

[PlaysFamily(PrintedSacrificeCostFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class PrintedSacrificeProofTests
{
    private const string Id = "line." + PrintedSacrificeCostFamily.FamilyName;
    private static readonly PrintedSacrificeProof Proof = new();

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(PrintedSacrificeCostFamily.FamilyName);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayByName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task TheCardPaysItsPrintedCost(string name) => PlayByName(name);

    [Fact, ProvesFamily(Id, Scenario.Baseline)]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryWordingPaysAndItsRemovalFails()
    {
        if (!FamilyCards.ReleaseUses(Family)) return;
        var proof = ProofRunner.For(Proof);
        Assert.Equal(3, proof.PoolReadings.Count);
        foreach (var reading in proof.PoolReadings)
        {
            await proof.Baseline(reading);
            Assert.True(await proof.KillsLineRemoval(reading));
            foreach (var mutant in proof.Mutations(reading)) Assert.True(await proof.Kills(reading, mutant));
        }
    }

    [Fact, ProvesFamily(Id, Scenario.ControlChange), ProvesFamily(Id, Scenario.ThreeSeats)]
    public async Task PaymentUsesControlAndReturnsToOwner()
    {
        foreach (var reading in Proof.PoolReadings)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
            var card = PrintedSacrificeProof.MakeSpell(game, reading);
            var fodder = ScenarioKit.Steal(game, game.Players[^1], game.Alice, PrintedSacrificeProof.Fodder(reading.Parameters));
            game.AddMana(game.Alice, "{U}");
            Assert.True(await game.CastAsync(game.Alice, card));
            Assert.Contains(fodder, game.Players[^1].Zones.Graveyard.GetCards());
            await game.ResolveAsync();
        }
    }

    [Fact, ProvesFamily(Id, Scenario.Replacement)]
    public async Task SacrificeStillPaysWhenItIsExiled()
    {
        foreach (var reading in Proof.PoolReadings)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var card = PrintedSacrificeProof.MakeSpell(game, reading);
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            var fodder = game.Place(game.Alice, PrintedSacrificeProof.Fodder(reading.Parameters));
            game.AddMana(game.Alice, "{U}");
            Assert.True(await game.CastAsync(game.Alice, card));
            Assert.Equal(ZoneType.Exile, fodder.Zone);
            await game.ResolveAsync();
        }
    }

    [Fact, ProvesFamily(Id, Scenario.Copy)]
    public async Task CopyPaysNothing()
    {
        foreach (var reading in Proof.PoolReadings)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var card = PrintedSacrificeProof.MakeSpell(game, reading);
            var fodder = game.Place(game.Alice, PrintedSacrificeProof.Fodder(reading.Parameters));
            var other = game.Place(game.Bob, PrintedSacrificeProof.Fodder(reading.Parameters));
            game.AddMana(game.Alice, "{U}");
            var hand = game.Bob.Zones.Hand.GetCards().Count();
            Assert.True(await game.CastAsync(game.Alice, card));
            await ScenarioKit.CopyAndResolve(game, game.Bob, []);
            Assert.Equal(ZoneType.Graveyard, fodder.Zone);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
            Assert.Equal(hand + 1, game.Bob.Zones.Hand.GetCards().Count());
        }
    }

    [Fact, ProvesFamily(Id, Scenario.LastKnownInformation)]
    public async Task PaidSacrificeStaysPaidWhenSpellIsCountered()
    {
        foreach (var reading in Proof.PoolReadings)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var card = PrintedSacrificeProof.MakeSpell(game, reading);
            var fodder = game.Place(game.Alice, PrintedSacrificeProof.Fodder(reading.Parameters));
            game.AddMana(game.Alice, "{U}");
            Assert.True(await game.CastAsync(game.Alice, card));
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "{U}{U}", game.Services.Stack.Top!);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, card.Zone);
            Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        }
    }

    [Theory]
    [InlineData("two creatures")]
    [InlineData("a permanent or pay {2}")]
    [InlineData("any number of creatures")]
    public void ACostWithOtherPaymentRulesRemainsUnread(string noun)
    {
        var row = new CardEntity
        {
            Name = "Cost Fixture", Layout = "normal", TypeLine = "Sorcery", ManaCost = "{U}",
            OracleText = $"As an additional cost to cast this spell, sacrifice {noun}.\nDraw two cards.",
        };
        Assert.Contains(DefinitionGenerator.Generate(row).Refusals, reason => reason.StartsWith("line 1 ", StringComparison.Ordinal));
    }

    [Fact]
    public void ADeclarationWithTheWrongFilterOrCountIsRejected()
    {
        var cost = PrintedSacrificeCostFamily.CostOf("a nonland permanent")!;
        Assert.Throws<ArgumentException>(() => new PrintedSacrificeDef(new(cost.Filter, 2, cost.Noun)));
        Assert.Throws<ArgumentException>(() => new PrintedSacrificeDef(new(Targeting.ObjectFilter.Any, 1, cost.Noun)));
    }

    internal static async Task PlayByName(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new PrintedSacrificeCostFamily();
        var reading = Assert.Single(PrintedLines.Of(row).Select(line => family.Read(row, line)).OfType<LineReading>());
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var fodder = game.Place(game.Alice, PrintedSacrificeProof.Fodder(reading.Parameters));
        game.AddMana(game.Alice, row.ManaCost!);
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates
            .OrderByDescending(candidate => ReferenceEquals(candidate, target)).Take(request.MinTargets).ToArray();
        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Stack, card.Zone);
    }
}
