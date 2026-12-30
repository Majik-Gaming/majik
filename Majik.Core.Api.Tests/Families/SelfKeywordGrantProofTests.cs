using Majik.Core.Api.Tests.WholeCards;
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
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A fixed mana activation gives one fixed keyword to the same battlefield object when it resolves. The effect applies in layer 6
/// and lasts through cleanup (CR 602.2, 400.7, 611.2c, 613.1f, 514.2, 702.2, 702.4, 702.7, 702.9, 702.10, 702.15, 702.17, 702.19,
/// 702.20, 702.111).
/// </summary>
public sealed class SelfKeywordGrantProof : WholeLineProof<SelfKeywordGrantFamily>
{
    internal static string Cost(LineReading reading) => reading.Parameters.Split(';')[0];

    internal static string Keyword(LineReading reading) => reading.Parameters.Split(';')[1];

    public override string PartitionOf(LineReading node) => Keyword(node) == SelfKeywordGrantFamily.RedProtection
        ? SelfKeywordGrantFamily.ProtectionObject : SelfKeywordGrantFamily.Marker;

    internal static bool HasGrant(Permanent source, string keyword) =>
        keyword == SelfKeywordGrantFamily.RedProtection
            ? source.Abilities.OfType<ProtectionAbility>().Any(ability => ability.IsCurrentlyActive && ability.Quality == "red")
            : CombatAbilities.HasKeyword(source, keyword);

    // A line that names its card is read on a card of that name (CR 201.5); the others on one with any name.
    protected override CardEntity Host(LineReading node) =>
        node.Rest is { } face && SelfKeywordGrantProofTests.FaceHosts.TryGetValue(face, out var card)
        ? EmbeddedCardRepository.Shared.GetByName(card)!
        : new CardEntity
        {
            Name = node.Self == "This creature" ? "Grant fixture" : node.Self!, TypeLine = "Creature", OracleText = Family.TryRender(node),
        };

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
        HasGrant(card, Keyword(original)).Should().BeFalse();
        scene.Facts["life"] = you.LifeTotal;
        ManaPayment.Add(game, you, ManaPayment.Pay(Cost(original), 0, 0).Units);
        if (card.Abilities.OfType<ActivatedAbility>().SingleOrDefault() is { } activation)
            await game.ActivateAsync(you, activation);
        HasGrant(card, Keyword(original)).Should().BeFalse();
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var subject = (Creature)scene.Facts["subject"]!;
        var keyword = Keyword((LineReading)scene.Facts["original"]!);
        HasGrant(subject, keyword).Should().BeTrue();
        HasGrant((Permanent)scene.Facts["bystander"]!, keyword).Should().BeFalse();
        Others.Where(other => other != keyword).Should().OnlyContain(other => !HasGrant(subject, other),
            "the grant gives that keyword and no other");
        (subject.Power, subject.Toughness, subject.IsTapped).Should().Be((1, 1, false));
        scene.You.ManaPool.Total.Should().Be(0);
        // A Phyrexian symbol of the printed cost is paid with its color; a mutated cost that asks for more is paid with 2 life instead (CR 107.4f, 118.3).
        scene.You.LifeTotal.Should().Be((int)scene.Facts["life"]! - ManaPayment.Pay(Cost((LineReading)scene.Facts["original"]!), 0, 0).Life);
        ScenarioKit.Unchanged(before, after, 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = Cost(node) + "{1};" + Keyword(node) };
        // The next and the previous keyword of the family's list: another grant, never the printed one (CR 613.1f).
        var at = Others.IndexOf(Keyword(node));
        yield return node with { Parameters = Cost(node) + ";" + Others[(at + 1) % Others.Length] };
        yield return node with { Parameters = Cost(node) + ";" + Others[(at + Others.Length - 1) % Others.Length] };
    }

    private static readonly ImmutableArray<string> Others = SelfKeywordGrantFamily.Keywords;
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("self-keyword-grant")]
[CatalogOwner(typeof(SelfKeywordGrantFamily), "family:self-keyword-grant", "row:3d6a993b4c05",
    "row:2e4198a50492", "row:0d0cdfdaa64f", "row:2cc9ed304199", "row:43c89873fffb",
    "row:c849dbcab1de", "row:026e57840f67", "row:045fc30c93bd", "row:ef07ef4a1aad",
    "row:d8b757efe984", "row:a65e376f0d61", "row:b99b5dcd4e1e", "row:f0f27566f3f4",
    "row:3e4d008c0cd5", "row:200a48ac0d59", "row:9a72bfb959c6", "row:f1ac52db713c",
    "row:f32f27264ada", "row:13e5ec5f1192", "row:11d71334f574", "row:b2c1831a4ea8", "row:7b644541b5cf",
    "row:80075bc668c0", "row:4996c976889c", "row:25be54f65103", "row:33367feebdc2", "row:a92fae962b1d")]
public sealed partial class SelfKeywordGrantProofTests(ITestOutputHelper output)
{
    internal const string TransformCard = "Panicked Bystander // Cackling Culprit";
    internal const string Kytheon = "Kytheon, Hero of Akros // Gideon, Battle-Forged";
    internal const string KytheonFace = "Kytheon, Hero of Akros";
    internal static readonly ImmutableDictionary<string, string> FaceHosts = ImmutableDictionary<string, string>.Empty
        .Add("Cackling Culprit", TransformCard).Add(KytheonFace, Kytheon);
    private const string ProtectionObject = SelfKeywordGrantFamily.ProtectionObject;
    private const string FamilyId = "line.self-keyword-grant";
    private const string Marker = SelfKeywordGrantFamily.Marker;
    private const string Swarm = "Battlefly Swarm";
    private static readonly SelfKeywordGrantFamily Family = new();
    private static readonly SelfKeywordGrantProof Proof = new();
    private static readonly ImmutableArray<string> Unlocked =
    [
        // Claimed whole once scry is a triggered row.
        "Reaper of the Wilds",
        // PR 1, deathtouch
        Swarm, "Fetid Imp", "Mardu Hateblade", "Moonglove Changeling", "Narnam Cobra", "Pestilent Wolf", "Poison Dart Frog",
        "Riveteers Initiate", "Searchlight Geist", "Skittering Heartstopper", "Twilight Panther", "Vectis Silencers",
        // PR 2, the other plain combat keywords
        "Bastion Mastodon", "Bladed Sentinel", "Blighted Bat", "Boreal Griffin", "Cabaretti Initiate", "Cloudheath Drake",
        "Cobalt Golem", "Death-Hood Cobra", "Disciple of the Old Ways", "Dukhara Peafowl", "Emerald Dragonfly",
        "Fallaji Chaindancer", "Goblin Balloon Brigade", "Gruul Nodorog", "Gust-Skimmer", "Henge Guardian", "Igneous Golem",
        "Insatiable Souleater", "Kessig Wolf", "Killer Whale", "Kor Sky Climber", "Leaping Master", "Llanowar Cavalry",
        "Malachite Golem", "Manta Riders", "Mantis Engine", "Moopsy", "Moorland Inquisitor", "Noble Panther", "Obscura Initiate",
        "Patagia Golem", "Pestilent Kathari", "Prakhata Pillar-Bug", "Roofstalker Wight", "Saberclaw Golem", "Senate Courier",
        "Serpentine Kavu", "Shriekdiver", "Steeple Creeper", "Stonefare Crocodile", "Stream Hopper", "Titanium Golem",
        "Towering Thunderfist", "Unyielding Krumar", "Viashino Grappler", "Volcano Imp", "Wall of Tanglecord",
        "War-Spike Changeling", "Weldfast Monitor", "Whiptongue Frog",
        // PR 3, protection and other grants with rules beyond ordinary combat keywords
        "Advanced Hoverguard", "Amaranthine Wall", "Deeptread Merrow", "Enslaved Scout", "Frost Raptor", "Giant Crab",
        "Glimmering Angel", "Grappling Sundew", "Hooded Kavu", "Horror of the Dim", "Keeper of Kookus", "Pestilent Souleater",
        "Resolute Rider", "River Merfolk", "Shore Snapper", "Sighted-Caste Sorcerer", "Soltari Emissary", "Thornling",
        "Vector Asp", "Wily Bandar",
        // Their intrinsic protection now has a separate complete rule proof.
        "Knight of Stromgald", "Order of Leitbur", "Order of the Ebon Hand", "Order of the White Shield",
        "Stillmoon Cavalier", "Stromgald Crusader", "White Shield Crusader",
        // Built by a factory or by the existing runtime; their grant line is now the family's.
        "Flinthoof Boar", "Frog Butler", "Sarcomite Myr", "Skithiryx, the Blight Dragon",
        // Its other line, "Target creature can't block this turn", is read now (Majik-Gaming/majik#6234).
        "Goblin Rimerunner",
        // Its other line is a pair blocking restriction ("can't block creatures with power 2 or greater", CR 509.1b), proved by
        // the blocking-pair family: with both lines proved the card is complete.
        "Ironclaw Buzzardiers",
        // Likewise with its pair restriction, "can't block white creatures with power 2 or greater" (Majik-Gaming/majik#6406).
        "Orcish Veteran",
        // Their other activations are now proved by the fixed self-pump partitions.
        "Kavu Glider", "Skyship Stalker", "Truefire Paladin",
        // its sacrifice line is pump-activation's
        "Spectacular Spider-Man",
        // Its other line returns it to its owner's hand, read and proved by simple-activation (Majik-Gaming/majik#6978).
        "Savage Knuckleblade",
    ];

    // The family claims Boros Reckoner's line too, but its characteristics and damage trigger are not proved in a game yet:
    // the record keeps the card refused until they are (it was refused before this change).
    private const string ReckonerStillOpen = "Boros Reckoner";

    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableSortedDictionary<string, string>.Empty
        .WithComparers(StringComparer.Ordinal)
        .Add(TransformCard, "#5486 The back-face activation reads, while the transform layout has no generated definition.")
        .Add(Kytheon, "#5507 The front-face activation reads, while the exile-and-return-transformed layout and other lines are unproved.");

    // Keep inspected but unproved lines visible to the family inventory.
    public static bool Selects(CardEntity card) => NotYet.ContainsKey(card.Name) || FamilyCards.Rows().Contains(card);

    public static TheoryData<string> Cards => Family.Cards();

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheCompleteDefinitionsAndClaimsArePlayable(int seats)
    {
        var names = SelfKeywordGrantInventory.Lines.Select(line => line.Card).Distinct().ToArray();
        // The release lists are independent of the reader and its claims. A released card in the
        // printed inventory must be both claimed here and playable, even if a later family completed it.
        var unlocked = Unlocked.Union(names.Intersect(ReleasedCardsAtFourSeatsInAGameTests.Names)).ToArray();
        Family.Claims().Select(claim => claim.Item1.Card).Distinct().Should().BeEquivalentTo(unlocked.Append(ReckonerStillOpen));
        var refused = CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats);
        foreach (var card in refused) output.WriteLine($"{seats} seats: {card.Name}: {card.Reason}");
        refused.Select(result => result.Name).Should().BeEquivalentTo(names.Except(unlocked));
    }

    public static TheoryData<string, string, string?> MarkerReadings => Readings(Marker);

    public static TheoryData<string, string, string?> ProtectionReadings => Readings(ProtectionObject);

    private static TheoryData<string, string, string?> Readings(string partition)
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var reading in ProofRunner.For(Proof).Cases.Cast<LineReading>().Where(reading => Proof.PartitionOf(reading) == partition))
            data.Add(reading.Parameters, reading.Self!, reading.Rest);
        return data;
    }

    [Theory]
    [MemberData(nameof(MarkerReadings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Marker)]
    public Task EachReadingFromThePoolWorksInTheTypedFixture(string parameters, string self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Theory]
    [MemberData(nameof(ProtectionReadings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ProtectionObject)]
    public Task TheProtectionReadingWorksInTheTypedFixture(string parameters, string self, string? face) =>
        ProofRunner.For(Proof).Baseline(new LineReading(Family.Name, parameters, self, face));

    [Fact]
    public void EveryPrintedLineTheFamilyReadsIsOnThePlansInventoryAndRoundTripsThroughItsOwnFaceAndTypedFrame()
    {
        var actual = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText)))).Where(hit => hit.Reading is not null).ToArray();
        actual.Select(hit => (hit.Card.Name, SelfKeywordGrantProof.Keyword(hit.Reading!), SelfKeywordGrantProof.Cost(hit.Reading!)))
            .Should().BeEquivalentTo(SelfKeywordGrantInventory.Lines);
        actual.Should().HaveCount(156);
        foreach (var (card, line, found) in actual)
        {
            var faceName = FaceHosts.SingleOrDefault(face => face.Value == card.Name).Key;
            var self = SelfKeywordGrantInventory.Named.GetValueOrDefault(card.Name, "This creature");
            var reading = new LineReading(Family.Name, found!.Parameters, self, faceName);
            found.Should().Be(reading, card.Name);
            Family.TryRender(reading).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
            Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(
                Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _));
        }
    }

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedCards(string name) => Plays(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Marker)]
    public Task PlayedUnderAnotherController() => Proof.Sweep(Marker, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Marker)]
    public Task PlayedInAThreeSeatGame() => Proof.Sweep(Marker, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Marker)]
    public Task PlayedOnACopyOfAGrantedSource() => Proof.Sweep(Marker, Variant.Copy, Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ProtectionObject)]
    public Task ProtectionUnderAnotherController() => PlayProtection(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ProtectionObject)]
    public Task ProtectionInAThreeSeatGame() => PlayProtection(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ProtectionObject)]
    public Task ProtectionOnACopyOfAGrantedSource() => PlayProtection(Variant.Copy);

    // Plays every card that prints the grant: Keeper of Kookus, and Thick-Skinned Goblin, which its echo payment still keeps refused.
    private Task PlayProtection(Variant variant)
    {
        var cards = SelfKeywordGrantInventory.Lines.Where(line => line.Keyword == RedProtection)
            .Select(line => line.Card).Distinct().ToArray();
        return ScenarioSweep.Run(Family.Name + " " + ProtectionObject, cards, variant, Plays, output);
    }

    /// <summary>The family's reading of the card's line that grants <paramref name="keyword"/>; a card may have several.</summary>
    private static LineReading Reading(string name = Swarm, string keyword = "Deathtouch") =>
        ReadingsOf(name).Single(reading => SelfKeywordGrantProof.Keyword(reading) == keyword);

    private static IReadOnlyList<LineReading> ReadingsOf(string name)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        return [.. PrintedLines.Of(printed).Select(line => Family.Read(printed, line.RecordText)).OfType<LineReading>()];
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
        var (units, life) = ManaPayment.Pay(SelfKeywordGrantProof.Cost(reading), 0, choice);
        var before = player.LifeTotal;
        ManaPayment.Add(game, player, units);
        (await game.ActivateAsync(player, Ability(card, reading))).Should().BeTrue();
        player.ManaPool.Total.Should().Be(0);
        player.LifeTotal.Should().Be(before - life, "a Phyrexian symbol paid with life costs exactly 2 (CR 107.4f, 118.3)");
    }

    private static async Task Plays(string name, Variant variant)
    {
        foreach (var reading in ReadingsOf(name)) await Plays(name, reading, variant);
    }

    private static async Task Plays(string name, LineReading reading, Variant variant)
    {
        var keyword = SelfKeywordGrantProof.Keyword(reading);
        var cost = SelfKeywordGrantProof.Cost(reading);
        for (var choice = 0; choice < ManaPayment.Choices(cost); choice++)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            ControlStateEventGame.SustainForOtherLines(game, name, game.Players.ToArray());
            var source = (Creature)(variant switch
            {
                Variant.Copy => table.Stage(name),
                Variant.ThreeSeats => ScenarioKit.Steal(game, game.Alice, game.Bob, name),
                _ => table.Arrive(name),
            });
            SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
            var controller = source.Controller!;
            var ability = Ability(source, reading);
            var payment = ManaPayment.Pay(cost, 0, choice).Units;
            // An untapped source with its own mana ability could supplement the deliberately short pool.
            var isolatePool = !source.IsTapped && source.Abilities.OfType<IManaAbility>().Any();
            if (isolatePool) source.Tap();
            // A tapless ability can still sacrifice its own source for the missing mana.
            var keepSource = source.Abilities.OfType<IManaAbility>().Any(a => !a.TapsAsCost && a.CostSacrificesOrDiscards)
                ? RuleEffects.CantBeSacrificed(source, Selector.Source) : null;
            if (keepSource is not null) game.Services.Effects.Register(keepSource);
            var life = controller.LifeTotal;
            foreach (var wrong in ManaPayment.OfTheWrongKind(cost, 0).Select(w => w.Pool).Append(payment.Skip(1).ToArray()))
            {
                // A Phyrexian symbol is paid with its color or with 2 life (CR 107.4f), which a player with 1 life cannot pay (CR 119.4).
                if (ManaPayment.Symbols(cost).Any(symbol => symbol.EndsWith("/P", StringComparison.Ordinal))) controller.LifeTotal = 1;
                ManaPayment.Add(game, controller, wrong);
                var pool = controller.ManaPool;
                (await game.ActivateAsync(controller, ability)).Should().BeFalse();
                controller.ManaPool.Should().Be(pool);
                game.Services.Stack.Count.Should().Be(0);
                controller.EmptyManaPool();
                controller.LifeTotal = life;
            }
            if (keepSource is not null) game.Services.Effects.Unregister(keepSource);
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
            SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeFalse();
            if (variant == Variant.ThreeSeats) game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
            await game.ResolveAsync();
            SelfKeywordGrantProof.HasGrant(source, keyword).Should().BeTrue();
            SelfKeywordGrantProof.HasGrant(bystander, keyword).Should().BeFalse();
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
            SelfKeywordGrantProof.HasGrant(copy, keyword).Should().BeFalse();
            await Activate(game, table.You, copy, reading, choice);
            await game.ResolveAsync();
            SelfKeywordGrantProof.HasGrant(copy, keyword).Should().BeTrue();
            SelfKeywordGrantProof.HasGrant(bystander, keyword).Should().BeFalse();
        }
    }
}
