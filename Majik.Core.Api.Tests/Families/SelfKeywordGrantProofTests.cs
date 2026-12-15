using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A fixed mana activation gives deathtouch to the same battlefield object when it resolves. The effect applies in layer 6
/// and lasts through cleanup (CR 602.2, 400.7, 611.2c, 613.1f, 514.2, 702.2).
/// </summary>
public sealed class SelfKeywordGrantProof : WholeLineProof<SelfKeywordGrantFamily>
{
    internal static string Cost(LineReading reading) => reading.Parameters.Split(';')[0];

    public override string PartitionOf(LineReading node) => SelfKeywordGrantFamily.Marker;

    protected override CardEntity Host(LineReading node) => node.Rest is not null
        ? EmbeddedCardRepository.Shared.GetByName(SelfKeywordGrantProofTests.TransformCard)!
        : new CardEntity { Name = "Grant fixture", TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["original"] = node;
        scene.Facts["bystander"] = scene.Game.Place(scene.Game.Bob, "Grizzly Bears");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = (LineReading)scene.Facts["original"]!;
        if (original.Rest != node.Rest) throw new NotSupportedException("The ability belongs to its printed face.");
        var builder = CardDefinition.Creature("Grant fixture", "{1}", 1, 1);
        if (!omitLine) builder.WithAbility(Family.Define(node)!.Value[0]);
        var card = game.Place(you, (Creature)DefinitionBuild.Build(builder, you));
        scene.Facts["subject"] = card;
        CombatAbilities.HasDeathtouch(card).Should().BeFalse();
        ManaPayment.Add(game, you, ManaPayment.Pay(Cost(original), 0, 0).Units);
        if (card.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
            await game.ActivateAsync(you, activation);
        CombatAbilities.HasDeathtouch(card).Should().BeFalse();
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var subject = (Creature)scene.Facts["subject"]!;
        CombatAbilities.HasDeathtouch(subject).Should().BeTrue();
        CombatAbilities.HasDeathtouch((Permanent)scene.Facts["bystander"]!).Should().BeFalse();
        (subject.Power, subject.Toughness, subject.IsTapped).Should().Be((1, 1, false));
        scene.You.ManaPool.Total.Should().Be(0);
        ScenarioKit.Unchanged(before, after, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = Cost(node) + "{1};Deathtouch" };
        yield return node with { Parameters = Cost(node) + ";Reach" };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("self-keyword-grant")]
[CatalogOwner(typeof(SelfKeywordGrantFamily), "family:self-keyword-grant", "row:3d6a993b4c05")]
public sealed partial class SelfKeywordGrantProofTests(ITestOutputHelper output)
{
    internal const string TransformCard = "Panicked Bystander // Cackling Culprit";
    private const string FamilyId = "line.self-keyword-grant";
    private const string Marker = SelfKeywordGrantFamily.Marker;
    private const string Swarm = "Battlefly Swarm";
    private static readonly SelfKeywordGrantFamily Family = new();
    private static readonly SelfKeywordGrantProof Proof = new();
    private static readonly ImmutableArray<string> Unlocked =
    [
        Swarm, "Fetid Imp", "Mardu Hateblade", "Moonglove Changeling", "Narnam Cobra", "Pestilent Wolf", "Poison Dart Frog",
        "Riveteers Initiate", "Searchlight Geist", "Skittering Heartstopper", "Twilight Panther", "Vectis Silencers",
    ];

    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableDictionary<string, string>.Empty.Add(
        TransformCard, "#6100 The back-face activation reads, while the transform layout has no generated definition.");

    // Keep an inspected face visible to the proof inventory even though the whole card has unproved lines.
    public static bool Selects(CardEntity card) => NotYet.ContainsKey(card.Name) || FamilyCards.Rows().Contains(card);

    public static TheoryData<string> Cards => Family.Cards();

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheCompleteDefinitionsAndClaimsArePlayable(int seats)
    {
        Family.Claims().Select(claim => claim.Item1.Card).Should().BeEquivalentTo(Unlocked);
        CardPlayability.RefusedIn(Unlocked, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    public static TheoryData<string, string, string?> Readings()
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var reading in ProofRunner.For(Proof).Cases.Cast<LineReading>())
            data.Add(reading.Parameters, reading.Self!, reading.Rest);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Marker)]
    public Task EachReadingFromThePoolWorksInTheTypedFixture(string parameters, string self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Fact]
    public void AllTwentyPrintedLinesRoundTripThroughTheirOwnFaceAndTypedFrame()
    {
        var expected = new (string Name, int Line, string Cost)[]
        {
            (Swarm, 2, "{B}"), ("Death-Hood Cobra", 2, "{1}{G}"), ("Endling", 2, "{B}"), ("Fetid Imp", 2, "{B}"),
            ("Hackrobat", 2, "{B}"), ("Mardu Hateblade", 1, "{B}"), ("Moonglove Changeling", 2, "{B}"), ("Narnam Cobra", 1, "{G}"),
            (TransformCard, 4, "{1}{B}"), ("Pestilent Wolf", 1, "{2}{G}"), ("Poison Dart Frog", 3, "{2}"),
            ("Reaper of the Wilds", 2, "{B}"), ("Riveteers Initiate", 1, "{1}{B/G}"), ("Searchlight Geist", 2, "{3}{B}"),
            ("Seraph of the Scales", 3, "{B}"), ("Skittering Heartstopper", 1, "{B}"), ("Slaughter Drone", 2, "{C}"),
            ("Twilight Panther", 1, "{B}"), ("Vectis Silencers", 1, "{2}{B}"), ("Warehouse Tabby", 2, "{1}{B}"),
        };
        var actual = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText)))).Where(hit => hit.Reading is not null).ToArray();
        actual.Select(hit => (hit.Card.Name, hit.Line.Number, SelfKeywordGrantProof.Cost(hit.Reading!))).Should().BeEquivalentTo(expected);
        foreach (var (card, line, found) in actual)
        {
            var faceName = card.Name == TransformCard ? "Cackling Culprit" : null;
            var reading = new LineReading(Family.Name, SelfKeywordGrantProof.Cost(found!) + ";Deathtouch", "This creature", faceName);
            found.Should().Be(reading);
            Family.TryRender(reading).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
            var face = faceName is null ? card : new CardEntity { Name = faceName, TypeLine = "Creature" };
            Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(
                Grammar.Engine.ReadLine<ActivatedAbilityDef>(line.Text, face, out _));
        }
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public Task PrintedCards(string name) => Plays(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Marker)]
    public Task PlayedUnderAnotherController() => Proof.Sweep(Marker, Variant.ControlChange, Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Marker)]
    public Task PlayedInAThreeSeatGame() => Proof.Sweep(Marker, Variant.ThreeSeats, Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Marker)]
    public Task PlayedOnACopyOfAGrantedSource() => Proof.Sweep(Marker, Variant.Copy, Plays, output);

    private static LineReading Reading(string name = Swarm)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        return PrintedLines.Of(printed).Select(line => Family.Read(printed, line.RecordText)).OfType<LineReading>().Single();
    }

    private static ActivatedAbility Ability(Permanent card, LineReading reading)
    {
        var frame = Family.Define(reading)!.Value[0];
        var ability = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(item => item.Definition == frame).Which;
        ability.Label.Should().Be(Family.TryRender(reading));
        ability.TargetRequests.Should().BeEmpty();
        return ability;
    }

    private static async Task Activate(TestGame game, Player player, Permanent card, LineReading reading, int choice = 0)
    {
        ManaPayment.Add(game, player, ManaPayment.Pay(SelfKeywordGrantProof.Cost(reading), 0, choice).Units);
        (await game.ActivateAsync(player, Ability(card, reading))).Should().BeTrue();
        player.ManaPool.Total.Should().Be(0);
    }

    private static async Task Plays(string name, Variant variant)
    {
        var reading = Reading(name);
        var cost = SelfKeywordGrantProof.Cost(reading);
        for (var choice = 0; choice < ManaPayment.Choices(cost); choice++)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var source = (Creature)(variant switch
            {
                Variant.Copy => table.Stage(name),
                Variant.ThreeSeats => ScenarioKit.Steal(game, game.Alice, game.Bob, name),
                _ => table.Arrive(name),
            });
            CombatAbilities.HasDeathtouch(source).Should().BeFalse();
            var controller = source.Controller!;
            var ability = Ability(source, reading);
            var payment = ManaPayment.Pay(cost, 0, choice).Units;
            // An untapped source with its own mana ability could supplement the deliberately short pool.
            var isolatePool = !source.IsTapped && source.Abilities.OfType<IManaAbility>().Any();
            if (isolatePool) source.Tap();
            foreach (var wrong in ManaPayment.OfTheWrongKind(cost, 0).Select(w => w.Pool).Append(payment.Skip(1).ToArray()))
            {
                ManaPayment.Add(game, controller, wrong);
                var pool = controller.ManaPool;
                (await game.ActivateAsync(controller, ability)).Should().BeFalse();
                controller.ManaPool.Should().Be(pool);
                game.Services.Stack.Count.Should().Be(0);
                controller.EmptyManaPool();
            }
            if (isolatePool) source.Untap();
            var bystander = (Permanent)game.Place(table.Foe, name);
            var stats = (source.Power, source.Toughness, source.IsTapped);
            var reference = source.Ref;
            if (variant == Variant.ThreeSeats)
            {
                game.AddMana(game.Alice, "U");
                game.AddMana(game.Carol, "R");
            }
            await Activate(game, controller, source, reading, choice);
            game.Services.Stack.Count.Should().Be(1);
            CombatAbilities.HasDeathtouch(source).Should().BeFalse();
            if (variant == Variant.ThreeSeats) game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
            await game.ResolveAsync();
            CombatAbilities.HasDeathtouch(source).Should().BeTrue();
            CombatAbilities.HasDeathtouch(bystander).Should().BeFalse();
            (source.Power, source.Toughness, source.IsTapped).Should().Be(stats);
            game.Services.Stack.Count.Should().Be(0);
            if (variant == Variant.ThreeSeats)
            {
                source.Ref.Should().Be(reference);
                source.Owner.Should().BeSameAs(game.Alice);
                source.Controller.Should().BeSameAs(game.Carol);
                game.Alice.ManaPool.Total.Should().Be(1);
                game.Carol.ManaPool.Total.Should().Be(1);
            }
            if (variant != Variant.Copy) continue;

            var copy = TokenFactory.CreateCopies(source, table.You, 1, game.Services.Zones).Single();
            CombatAbilities.HasDeathtouch(copy).Should().BeFalse();
            await Activate(game, table.You, copy, reading, choice);
            await game.ResolveAsync();
            CombatAbilities.HasDeathtouch(copy).Should().BeTrue();
            CombatAbilities.HasDeathtouch(bystander).Should().BeFalse();
        }
    }
}
