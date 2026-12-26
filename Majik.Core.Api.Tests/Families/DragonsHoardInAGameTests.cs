using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SourceCounterDrawProof : WholeLineProof<SourceCounterDrawFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Draw Fixture", TypeLine = "Artifact", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact("Draw Fixture", "");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) definition.WithAbility(ability);
        var source = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        source.Counters.Add(CounterType.Gold, 2);
        scene.Facts["source"] = source;
        if (DragonsHoardInAGameTests.DrawAbility(source) is { } draw)
            (await scene.Game.ActivateAsync(scene.You, draw)).Should().BeTrue();
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var source = (Permanent)scene.Facts["source"]!;
        source.IsTapped.Should().BeTrue();
        source.Counters.Count(CounterType.Gold).Should().Be(1);
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(1));
        after[0].Library.Should().Be(before[0].Library - 1);
        ScenarioKit.Unchanged(before, after, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "charge" };
        yield return node with { Parameters = "two gold" };
    }
}

/// <summary>Dragon entries and the two uses of the Hoard's tap before and after a real payment.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(SourceCounterDrawFamily), "family:source-counter-draw")]
[PlaysFamily(SourceCounterDrawFamily.FamilyName)]
public sealed class DragonsHoardInAGameTests
{
    internal const string Hoard = "Dragon's Hoard";
    private const string Dragon = "Universal Automaton";
    private const string DrawFamily = "line." + SourceCounterDrawFamily.FamilyName;
    private const string EntryFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Entry = TriggeredLineFamily.EntryGoldCounter;
    private const string DrawText = "{T}, Remove a gold counter from this artifact: Draw a card.";

    [Fact]
    [ProvesFamily(DrawFamily, Scenario.Baseline)]
    public async Task EachPrintedDrawReadingPaysAndDraws()
    {
        var proof = ProofRunner.For(new SourceCounterDrawProof());
        var reading = proof.Cases.Cast<LineReading>().Should().ContainSingle().Which;
        await proof.Baseline(reading);
    }

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards => new SourceCounterDrawFamily().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task NamedCardDrawsOnlyAfterPayingItsOwnGold(string card)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, card);
        var spare = (Permanent)game.Place(game.Alice, card);
        source.Counters.Add(CounterType.Charge, 3);
        spare.Counters.Add(CounterType.Gold, 3);
        var draw = DrawAbility(source);
        draw.Should().NotBeNull();
        (await game.ActivateAsync(game.Alice, draw!)).Should().BeFalse();
        source.IsTapped.Should().BeFalse();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        source.Counters.Add(CounterType.Gold, 2);
        var payment = new List<string>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(tap => { if (tap.Permanent == source) payment.Add("tap"); });
        game.Services.EventBus.Subscribe<CountersRemovedEvent>(removed => { if (removed.Target == source) payment.Add(removed.CounterType.Name); });
        var drawn = game.Record<CardDrawnEvent>();
        (await game.ActivateAsync(game.Alice, draw!)).Should().BeTrue();
        payment.Should().Equal("tap", "Gold");
        source.Counters.Count(CounterType.Gold).Should().Be(1);
        source.Counters.Count(CounterType.Charge).Should().Be(3);
        spare.Counters.Count(CounterType.Gold).Should().Be(3);
        drawn.Should().BeEmpty("paying the cost does not resolve the ability");
        await game.ResolveAsync();

        drawn.Should().ContainSingle().Which.Player.Should().Be(game.Alice);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictGameCastsTheHoardAndPaysWithAGoldCounterFromItsDragon(int seats)
    {
        CardPlayability.RefusedIn([Hoard], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var playing = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(playing, playing, seats == 4 ? playing : null,
            dave: seats == 4 ? playing : null, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var source = (Permanent)await ScenarioKit.Cast(game, caster, Hoard, "3");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        await game.EnterAsync(caster, Dragon);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Gold).Should().Be(1);

        (await game.ActivateAsync(caster, DrawAbility(source)!)).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        source.Counters.Count(CounterType.Gold).Should().Be(0);
        await game.ResolveAsync();
        caster.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
        game.Players.Where(player => player != caster).Should().OnlyContain(player => !player.Zones.Hand.GetCards().Any());
    }

    [Theory]
    [InlineData("W")]
    [InlineData("U")]
    [InlineData("B")]
    [InlineData("R")]
    [InlineData("G")]
    public async Task TheHoardTapsForEveryPrintedColorWithoutGold(string color)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Hoard);
        var mana = ManaCost.Parse(color);
        var ability = source.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == mana);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        source.Counters.Count(CounterType.Gold).Should().Be(0);
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(mana, snow: false));
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(EntryFamily, Scenario.ControlChange, Partition = Entry)]
    [ProvesFamily(EntryFamily, Scenario.ThreeSeats, Partition = Entry)]
    [ProvesFamily(DrawFamily, Scenario.ControlChange)]
    [ProvesFamily(DrawFamily, Scenario.ThreeSeats)]
    public async Task EachOfTheThirdSeatsSimultaneousDragonsSuppliesItsOwnGold()
    {
        using var game = new TestGame(carol: new(Deck: ScenarioKit.Library));
        var source = ScenarioKit.Steal(game, game.Bob, game.Carol, Hoard);
        var entrants = new[]
        {
            game.Place(game.Bob, Dragon, ZoneType.Hand),
            game.Place(game.Carol, Dragon, ZoneType.Hand),
            game.Place(game.Alice, Dragon, ZoneType.Hand),
            game.Place(game.Carol, "Grizzly Bears", ZoneType.Hand),
        };
        game.Services.Zones.MoveCardsTo(
        [
            new(entrants[0], ZoneType.Battlefield, game.Carol), new(entrants[1], ZoneType.Battlefield, game.Carol),
            new(entrants[2], ZoneType.Battlefield, game.Alice), new(entrants[3], ZoneType.Battlefield, game.Carol),
        ]);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Gold).Should().Be(2);

        (await game.ActivateAsync(game.Carol, DrawAbility(source)!)).Should().BeTrue();
        source.Counters.Count(CounterType.Gold).Should().Be(1);
        await game.ResolveAsync();
        game.Carol.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    [ProvesFamily(EntryFamily, Scenario.Copy, Partition = Entry)]
    [ProvesFamily(DrawFamily, Scenario.Copy)]
    public async Task ACopyEarnsAndPaysItsOwnGoldUnderItsOwnController()
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, Hoard);
        source.Counters.Add(CounterType.Gold, 1);
        var copy = TokenFactory.CreateCopies(source, game.Bob, zones: game.Services.Zones).Single();
        copy.Counters.Count(CounterType.Gold).Should().Be(0);
        (await game.ActivateAsync(game.Bob, DrawAbility(copy)!)).Should().BeFalse();
        await game.EnterAsync(game.Bob, Dragon);
        await game.ResolveAsync();
        copy.Counters.Count(CounterType.Gold).Should().Be(1);
        (await game.ActivateAsync(game.Bob, DrawAbility(copy)!)).Should().BeTrue();
        await game.ResolveAsync();
        copy.Counters.Count(CounterType.Gold).Should().Be(0);
        source.Counters.Count(CounterType.Gold).Should().Be(1);
        source.IsTapped.Should().BeFalse();
        game.Bob.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
    }

    [Fact]
    [ProvesFamily(EntryFamily, Scenario.LastKnownInformation, Partition = Entry)]
    [ProvesFamily(DrawFamily, Scenario.LastKnownInformation)]
    public async Task ANewIncarnationNeitherReceivesOldFiringGoldNorPaysAgainForAStackedDraw()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, Hoard);
        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, DrawAbility(source)!)).Should().BeTrue();
        await game.EnterAsync(game.Alice, Dragon);
        game.Services.Triggers.PendingCount.Should().Be(1);
        var old = source.Ref;
        game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        source.Ref.Should().NotBe(old);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Gold).Should().Be(0);
        source.IsTapped.Should().BeFalse();
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
    }

    [Theory]
    [InlineData("Doubling Season", 2)]
    [InlineData("Solemnity", 0)]
    [ProvesFamily(EntryFamily, Scenario.Replacement, Partition = Entry)]
    public async Task AReplacementAppliesToEachIndividualGoldPlacement(string replacement, int expected)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Hoard);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var placements = game.Record<CounterAddedEvent>();
        await game.EnterAsync(game.Alice, Dragon);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Gold).Should().Be(expected);
        placements.Where(added => added.Target == source).Select(added => (added.CounterType, added.Amount))
            .Should().Equal(expected == 0 ? [] : new[] { (CounterType.Gold, expected) });
    }

    [Fact]
    public async Task ADragonWhoseEntryIsReplacedDoesNotEarnGold()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Hoard);
        await ScenarioKit.PutReplacement(game, game.Bob, "Containment Priest");
        var dragon = await game.EnterAsync(game.Alice, Dragon);
        dragon.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Gold).Should().Be(0);
    }

    [Fact]
    [ProvesFamily(DrawFamily, Scenario.Replacement)]
    public async Task ADrawLimitStillLeavesTheCostPaid()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        game.Place(game.Bob, "Narset, Parter of Veils");
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        await game.ResolveAsync();
        var source = (Permanent)game.Place(game.Alice, Hoard);
        source.Counters.Add(CounterType.Gold, 1);
        (await game.ActivateAsync(game.Alice, DrawAbility(source)!)).Should().BeTrue();
        await game.ResolveAsync();

        source.IsTapped.Should().BeTrue();
        source.Counters.Count(CounterType.Gold).Should().Be(0);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
    }

    [Theory]
    [InlineData("a gold counter", "two gold counters")]
    [InlineData("a gold counter", "a charge counter")]
    [InlineData("this artifact", "target artifact")]
    [InlineData("{T}, Remove", "Remove")]
    [InlineData("Draw a card.", "Draw two cards.")]
    [InlineData("Draw a card.", "Draw a card. Activate only as a sorcery.")]
    public void NeighboringActivationsHaveNoWholeLineProof(string before, string after)
    {
        var family = new SourceCounterDrawFamily();
        var real = EmbeddedCardRepository.Shared.GetByName(Hoard)!;
        family.Read(real, DrawText).Should().NotBeNull();
        var text = DrawText.Replace(before, after, StringComparison.Ordinal);
        var other = new CardEntity { Name = Hoard, TypeLine = "Artifact", OracleText = text };
        family.Read(other, text).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOracleBinderUsesTheSameCostAndEffectOnAPrintedArtifact(bool grantFirst)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, "Sol Ring");
        CardEntity Row(string text) => new() { Name = source.Name, TypeLine = "Artifact", OracleText = text };
        var grant = "Equipped creature has “Flying\n" + DrawText + "\nTrample.”";
        OracleActivatedAbilityBinder.BindPrinted(source, Row(grant), game.Alice);
        DrawAbility(source).Should().BeNull();

        var oracle = grantFirst ? grant + "\n" + DrawText : DrawText + "\n" + grant;
        OracleActivatedAbilityBinder.BindPrinted(source, Row(oracle), game.Alice);
        var draw = DrawAbility(source);
        draw.Should().NotBeNull();
        (await game.ActivateAsync(game.Alice, draw!)).Should().BeFalse();
        source.Counters.Add(CounterType.Gold, 1);
        (await game.ActivateAsync(game.Alice, draw!)).Should().BeTrue();
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Gold).Should().Be(0);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Equal(ScenarioKit.Library.Take(1));
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    [InlineData("", "")]
    public void ExtractedAndMissingParagraphsCannotSupplyTheHoardProof(string prefix, string suffix)
    {
        var data = EmbeddedCardRepository.Shared.GetByName(Hoard)!;
        var entry = PrintedLines.Of(data).Single(line => line.Number == 1).Text;
        foreach (var (family, line) in new (WholeLineFamily, string)[] { (new TriggeredLineFamily(), entry), (new SourceCounterDrawFamily(), DrawText) })
        {
            var source = new CardEntity { Name = Hoard, TypeLine = "Artifact",
                OracleText = prefix == "" ? "{T}: Add {C}." : prefix + line + suffix };
            family.Read(source, line).Should().BeNull();
        }
    }

    internal static ActivatedAbility? DrawAbility(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().SingleOrDefault(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.Draw });

    internal static async Task PlayEntries(TestGame game, Player controller, Player opponent, Permanent source)
    {
        game.Enter(opponent, Dragon);
        game.Enter(controller, "Grizzly Bears");
        game.Enter(controller, Dragon);
        game.Enter(controller, Dragon);
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Gold).Should().Be(2);
        source.Counters.Count(CounterType.Charge).Should().Be(0);
    }
}
