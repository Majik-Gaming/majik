using FluentAssertions;
using Majik.Bot.Decks;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SacrificeSourceFixedDrawProof : WholeLineProof<SacrificeSourceFixedDrawFamily>
{
    private const string Fixture = "Sacrifice draw fixture";

    protected override CardEntity Host(LineReading node)
    {
        var (name, type) = node.Self switch
        {
            "this land" => (Fixture, "Land"),
            "this creature" => (Fixture, "Creature — Bear"),
            "this artifact" => (Fixture, "Artifact"),
            { } printed => (printed, "Artifact"),
            _ => (Fixture, "Artifact"),
        };
        return new CardEntity { Name = name, TypeLine = type, OracleText = Family.TryRender(node) };
    }

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["original"] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var reading = (LineReading)scene.Facts["original"]!;
        var original = SacrificeSourceFixedDrawFamily.From(reading)!.Value;
        var host = Host(reading);
        var definition = original.Reference switch
        {
            "this land" => CardDefinition.Land(host.Name),
            "this creature" => CardDefinition.Creature(host.Name, "{0}", 2, 2),
            _ => CardDefinition.Artifact(host.Name, "{0}"),
        };
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var source = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        source.ClearSummoningSickness();
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(scene.Game, scene.You, source,
            original.Mana, original.Cards, original.Tap);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
        scene.Facts["draws"] = activation.Drawn.Count;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts["draws"].Should().Be(SacrificeSourceFixedDrawFamily.From(node)!.Value.Cards);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        yield return node with { Parameters = $"{(parts[0] == "{1}" ? "{2}" : "{1}")};{parts[1]};{parts[2]};{parts[3]}" };
        yield return node with { Parameters = $"{parts[0]};{(parts[1] == "1" ? "2" : "1")};{parts[2]};{parts[3]}" };
        yield return node with { Parameters = $"{parts[0]};{parts[1]};{(parts[2] == "tap" ? "untapped" : "tap")};{parts[3]}" };
        yield return node with { Parameters = $"{parts[0]};{parts[1]};{parts[2]};other" };
    }
}

[Trait("Category", "Guard")]
[PlaysFamily(SacrificeSourceFixedDrawFamily.FamilyName)]
public sealed class SacrificeSourceFixedDrawInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + SacrificeSourceFixedDrawFamily.FamilyName;
    private const string Cataract = "Blighted Cataract";
    private const string Apprentice = "Alchemist's Apprentice";
    private const string ShoreKeeper = "Shore Keeper";
    private static readonly SacrificeSourceFixedDrawFamily Family = new();

    private static readonly Lazy<HashSet<string>> Generated = new(() => typeof(CardNameAttribute).Assembly.GetTypes()
        .Select(DefinitionGenerator.CardOfGenerated).OfType<string>().ToHashSet(StringComparer.Ordinal));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity card, PrintedLine line) => Generated.Value.Contains(card.Name);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.ThreeSeats));

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<string, string> Readings()
    {
        var data = new TheoryData<string, string>();
        foreach (var reading in new SacrificeSourceFixedDrawProof().PoolReadings)
            data.Add(reading.Parameters, reading.Self!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task EveryReadingPaysThePrintedCostsAndDrawsItsFixedAmount(string parameters, string self) =>
        ProofRunner.For(new SacrificeSourceFixedDrawProof()).Baseline(new LineReading(Family.Name, parameters, self));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachNamedCardPaysAndDrawsInAGame(string name) => Play(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task TheNonownerWhoControlsTheSourcePaysAndDraws() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task TheThirdSeatCanPayAndDraw() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task ATokenCopySacrificesOnlyItself() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) => new SacrificeSourceFixedDrawProof().Sweep("", variant,
        (name, v) => Play(name, v), output, (name, v) => Play(name, v, omit: true));

    private static async Task Play(string name, Variant variant, bool omit = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        // What the card's other lines do when it is sacrificed is their own games' (CR 603.2).
        OtherLines.SilenceOwnEvents(game);
        var card = table.Put(name);
        card.Controller.Should().BeSameAs(table.You);
        var reading = Family.LinesOf(name).Should().ContainSingle().Which.Reading;
        var shape = SacrificeSourceFixedDrawFamily.From(reading)!.Value;
        var ability = ArtifactSacrificeDrawGame.AbilityOf(card, shape.Mana, shape.Tap);
        var definition = ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which;
        (definition with { SourceParagraph = null }).Should().Be(shape.Frame());
        ability.Label.Should().Be(Family.TryRender(reading));
        if (omit) card.RemoveAbility(ability);

        var activation = await Activate(game, table.You, card, shape);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
        if (!card.IsToken)
        {
            card.Zone.Should().Be(ZoneType.Graveyard);
            card.Owner!.Zones.Graveyard.GetCards().Should().Contain(card, "the controller paid but its owner keeps the card");
        }
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task TheOldActivationDrawsAfterItsSacrificedSourceReturns()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Cataract);
        var owner = source.Owner!;
        var activation = await Activate(game, table.You, source, ShapeOf(Cataract));
        var graveyard = source.Ref;

        game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, owner);
        source.Ref.Should().NotBe(graveyard);
        source.Controller.Should().BeSameAs(owner);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task DredgeCanReplaceTheFirstOfTwoDrawsAfterCashIn(bool accept)
    {
        using var game = Table.New(deck: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite"]);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        game.Script(game.Alice).QueueYesNo(accept);
        game.Script(game.Alice).QueueYesNo(accept);
        var source = Table.Of(game).Put(Cataract);
        var activation = await Activate(game, game.Alice, source, ShapeOf(Cataract));
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().Equal(accept ? [imp, top[5]] : top.Take(2));
        activation.Drawn.Select(e => e.Card).Should().Equal(accept ? [top[5]] : top.Take(2));
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(Cataract)]
    [InlineData(Apprentice)]
    public async Task CounteringTheActivationKeepsTheSacrificeAndAnyManaPaid(string name)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var activation = await Activate(game, table.You, source, ShapeOf(name));
        var stack = game.Services.Stack;
        var entry = new StackEntry(stack.Top!, stack.TopEntryId!.Value);
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", entry);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        activation.Sacrificed.Should().ContainSingle();
        activation.Drawn.Should().BeEmpty();
        table.You.ManaPool.IsEmpty.Should().BeTrue();
        stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task CopyingTheStackedActivationChangesOnlyWhoDraws()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Cataract);
        var activation = await Activate(game, table.You, source, ShapeOf(Cataract));
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Bob, game.Services.EventBus);
        await game.ResolveAsync();

        activation.Sacrificed.Should().ContainSingle();
        activation.Tapped.Should().ContainSingle();
        activation.Drawn.Select(e => e.Player).Should().Equal(game.Bob, game.Bob, table.You, table.You);
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
        stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task TapAndSummoningSicknessMatterOnlyWhenATapWasPrinted()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var creature = (Permanent)await game.EnterAsync(game.Alice, ShoreKeeper);
        var shape = ShapeOf(ShoreKeeper);
        game.AddMana(game.Alice, ArtifactSacrificeDrawGame.Paying(shape.Mana));
        var mana = game.Alice.ManaPool.Units.ToArray();
        var activation = ArtifactSacrificeDrawGame.AbilityOf(creature, shape.Mana, shape.Tap);
        creature.HasSummoningSickness.Should().BeTrue();
        (await game.ActivateAsync(game.Alice, activation)).Should().BeFalse();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Units.Should().Equal(mana);

        var apprentice = (Permanent)await game.EnterAsync(game.Alice, Apprentice);
        apprentice.Tap();
        apprentice.HasSummoningSickness.Should().BeTrue();
        var payment = await Activate(game, game.Alice, apprentice, ShapeOf(Apprentice));
        await ArtifactSacrificeDrawGame.ResolveAsync(payment);
    }

    [Theory]
    [InlineData("{5}{U};1;tap;land")]
    [InlineData("{5}{U};2;untapped;land")]
    [InlineData("{4}{U};2;tap;land")]
    public async Task AChangedDrawOrCostFailsTheOriginalGame(string parameters)
    {
        var original = Family.LinesOf(Cataract).Single().Reading;
        var runner = ProofRunner.For(new SacrificeSourceFixedDrawProof());
        var mutant = original with { Parameters = parameters };
        await runner.Baseline(mutant);
        (await runner.Kills(original, mutant)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CataractIsAdmittedAsACommanderLandAndPaysBeforePriority(int seats)
    {
        const string commander = "Tasigur, the Golden Fang";
        var cards = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Cataract], cards, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Cataract, 1), new("Island", 98)], [],
            GameFormat.Commander, cards, seats).Should().BeEmpty();

        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats,
            commanders: [[commander], ["Lathliss, Dragon Queen"], ["Ghalta, Primal Hunger"], ["Aurelia, the Warleader"]]);
        var card = Table.Of(game).Put(Cataract);
        var order = new List<string>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(e => { if (e.Permanent == card) order.Add("tap"); });
        game.Services.EventBus.Subscribe<PermanentSacrificedEvent>(e => { if (e.SacrificedCard == card) order.Add("sacrifice"); });

        var activation = await Activate(game, game.Alice, card, ShapeOf(Cataract));
        order.Should().Equal("tap", "sacrifice");
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
    }

    private static SacrificeSourceFixedDrawFamily.Shape ShapeOf(string name) =>
        SacrificeSourceFixedDrawFamily.From(Family.LinesOf(name).Single().Reading)!.Value;

    private static Task<ArtifactSacrificeDrawGame.Activation> Activate(TestGame game, Majik.Core.Players.Player you,
        Permanent card, SacrificeSourceFixedDrawFamily.Shape shape) =>
        ArtifactSacrificeDrawGame.ActivateAsync(game, you, card, shape.Mana, shape.Cards, shape.Tap);
}
