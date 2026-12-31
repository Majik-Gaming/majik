using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ConditionalCombatRestrictionProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + ConditionalCombatRestrictionFamily.FamilyName;
    private static readonly ConditionalCombatRestrictionFamily Family = new();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline()
    {
        var proof = new ConditionalCombatRestrictionProof();
        foreach (var reading in proof.PoolReadings) await ProofRunner.For(proof).Baseline(reading);
    }

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PrintedCard(string name) => Plays(name, Variant.Plain);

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
    public void LastKnownInformation() => new ConditionalCombatRestrictionInAGameTests().ALeavingAndReturningCreatureHasItsRuleOnce();

    private Task Sweep(Variant variant) =>
        new ConditionalCombatRestrictionProof().Sweep("", variant, (card, cell) => Plays(card, cell), output,
            (card, cell) => Plays(card, cell, omitLine: true));

    // The card itself in each board state.
    internal static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        // A card may print two of these rules: what either forbids is forbidden (CR 508.1c, 509.1b).
        var readings = Family.LinesOf(name).Select(line => line.Reading).ToArray();
        Assert.NotEmpty(readings);
        // The pair rule is proved separately. Use a creature it allows to ask about the conditional restriction.
        var blueBlocker = new BlockingPairFamily().LinesOf(name).Any(line => line.Reading.Parameters == "except;blue creatures");
        var expected = new List<string>();
        var observed = new List<string>();
        foreach (var board in ConditionalCombatRestrictionProof.WorldsFor(readings))
        {
            using var game = Table.New(variant);
            var world = board with { OtherSeats = game.Players.Count - 1 };
            var table = Table.Of(game);
            var card = table.Put(name);
            var effects = game.Services.Effects;
            if (omitLine) effects.Register(AbilityEffects.LoseAll(card));
            // Flying and the like would answer for the blocks: the rule is asked about alone.
            foreach (var keyword in card.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>().ToArray())
                effects.Register(AbilityEffects.RemoveUntilEndOfTurn(card, keyword.Keyword));
            effects.Register(AbilityEffects.Grant(card, "Reach"));
            // An artifact creature is printed as one.
            var printed = card.CardTypes.Contains(Core.Cards.Types.CardType.Artifact) ? "creature artifact" : "creature";
            var host = new Thing(name, ConditionalCombatRestrictionProof.HostTypes(printed, world),
                $"{string.Join(' ', card.GetEffectiveSubtypes())} {world.HostSubtype}".Trim(),
                (world.Power ?? card.GetEffectivePower()) + world.Counters);
            var answers = readings.Select(reading => ConditionalCombatRestrictionProof.Expected(reading.Parameters, host, world))
                .ToArray();
            expected.Add(ConditionalCombatRestrictionProof.Line(world,
                (answers.All(a => a.Attacks), answers.All(a => a.Blocks), answers.All(a => a.IsBlocked))));
            observed.Add(ConditionalCombatRestrictionProof.Line(world,
                ConditionalCombatRestrictionProof.Observe(game, table.You, table.Foe, card, world, blueBlocker)));
        }

        Assert.Equal(expected, observed);
        return Task.CompletedTask;
    }

    [Fact]
    public void EveryReadingRoundTrips()
    {
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).ToArray();
        Assert.NotEmpty(hits);
        foreach (var hit in hits)
        {
            Assert.Equal(hit.Line.RecordText, Family.TryRender(hit.Reading!));
            Assert.Equal(hit.Reading, Family.Uncite(Family.Cite(hit.Reading!), hit.Card));
        }

        // A face of a double-faced card is read only for an attack restriction.
        Assert.All(hits.Where(hit => hit.Card.Faces.Count > 0),
            hit => Assert.StartsWith("attack-unless;", hit.Reading!.Parameters, StringComparison.Ordinal));
        foreach (var form in new[]
        {
            "attack-block", "attack-block-unless;", "attack-unless;", "attack-if;", "block-unless;", "block-if;",
            "unblockable-while;", "unblockable-if;",
        })
            Assert.Contains(hits, hit => hit.Reading!.Parameters.StartsWith(form, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStrictIslandThresholdFailsTheInclusivePrintedRulesGame()
    {
        var proof = new ConditionalCombatRestrictionProof();
        var printed = Assert.Single(proof.PoolReadings,
            reading => reading.Parameters == "attack-unless;there are five or more Islands on the battlefield");
        var mutant = printed with { Parameters = "attack-unless;there are six or more Islands on the battlefield" };
        await ProofRunner.For(proof).Baseline(printed);
        using var scene = proof.NewScene();
        proof.Arrange(printed, scene);
        var before = scene.Snapshot();
        await proof.Play(mutant, scene);
        Assert.True(await FamilyAudit.AssertionFails(() =>
        {
            proof.Check(printed, scene, before, scene.Snapshot());
            return Task.CompletedTask;
        }));
    }

    [Fact]
    public void PoolReadings_GenerateMutantsForSpecificConditions()
    {
        var proof = new ConditionalCombatRestrictionProof();
        foreach (var (printed, taken) in new[]
        {
            ("block-unless;you control another Minotaur", "block-if;you control another Minotaur"),
            ("unblockable-while;you control no other creatures", "unblockable-while;you control no other artifacts"),
            ("block-if;you control an untapped land", "block-if;you control a land"),
            ("block-unless;you control a Vampire", "block-unless;you control another Vampire"),
            ("attack-unless;defending player controls an Island", "attack-if;defending player controls an Island"),
            ("attack-unless;defending player controls an Island", "attack-unless;you control an Island"),
            ("attack-if;defending player controls an untapped creature with power 3 or greater",
                "attack-if;defending player controls a creature with power 3 or greater"),
            ("attack-if;defending player controls an untapped creature with power 3 or greater",
                "attack-if;defending player controls an untapped creature with power 2 or less"),
            ("attack-unless;defending player controls an enchantment or an enchanted permanent",
                "attack-unless;defending player controls an enchantment"),
            ("attack-unless;defending player is poisoned", "attack-unless;you're poisoned"),
            ("attack-unless;defending player is the monarch", "attack-unless;you're the monarch"),
            ("attack-unless;there is a Mountain on the battlefield", "attack-unless;you control a Mountain"),
            ("attack-unless;you control another artifact", "attack-unless;you control an artifact"),
        })
        {
            var reading = proof.PoolReadings.First(r => r.Parameters == printed);
            Assert.Contains(proof.Mutations(reading), mutant => mutant.Parameters == taken);
        }
    }

    // Random boards against the judge written from the words (CR 508.1c, 508.5, 509.1b).
    [Fact]
    public void RandomBoardsAgreeWithTheWordsOfEveryPrintedCondition()
    {
        var proof = new ConditionalCombatRestrictionProof();
        var random = new System.Random(6269);
        var graveyards = new System.Random(9413);
        var things = ConditionalCombatRestrictionProof.Worlds.SelectMany(w => w.Mine).Distinct().ToArray();
        foreach (var reading in proof.PoolReadings)
            for (var board = 0; board < 25; board++)
            {
                Thing[] Some() => [.. things.Where(_ => random.Next(8) == 0)];
                var countsGraveyards = reading.Parameters.Contains("graveyard", StringComparison.Ordinal);
                var mine = countsGraveyards ? graveyards.Next(12) : 0;
                var theirs = countsGraveyards ? graveyards.Next(12) : 0;
                var kind = countsGraveyards ? graveyards.Next(4) : 0;
                var world = new World($"board {board}", Some(), Some())
                {
                    Poisoned = random.Next(3) == 0,
                    HostArtifact = random.Next(4) == 0,
                    TheyArePoisoned = random.Next(3) == 0,
                    Monarch = new[] { "", "you", "they" }[random.Next(3)],
                    Counters = random.Next(8),
                    Attached = new[] { "", "Equipment", "Aura" }[random.Next(3)],
                    Attacking = random.Next(2) == 0,
                    Speed = random.Next(5),
                    YourGraveyard = mine,
                    TheirGraveyard = theirs,
                    Lessons = kind == 1,
                    Instants = kind == 2,
                    YourCardTypes = kind == 3 && mine >= 2 ? (mine >= 3 ? 4 : 3) : 0,
                };
                using var game = new TestGame();
                var def = Core.Definitions.CardDefinition.Creature("Fixture Bird", "{4}", 4, 4)
                    .WithSubtype(Core.Cards.Types.CardSubtype.Bird);
                var host = (Permanent)game.Place(game.Alice,
                    (Permanent)Core.Definitions.DefinitionBuild.Build(def, game.Alice));
                var entity = new CardEntity { Name = "Fixture Bird", TypeLine = "Creature — Bird" };
                ConditionalCombatRestrictionFamily.Give(reading with { Self = "This creature" }, entity, host,
                    game.Services.Effects, 1, "rule");
                var facts = new Thing("Fixture", ConditionalCombatRestrictionProof.HostTypes("creature", world), "Bird",
                    4 + world.Counters);
                var expected = ConditionalCombatRestrictionProof.Expected(reading.Parameters, facts, world);
                var actual = ConditionalCombatRestrictionProof.Observe(game, game.Alice, game.Bob, host, world);
                Assert.True(expected == actual, $"{reading.Parameters}: {world}; expected {expected}, observed {actual}; "
                    + $"mine: {string.Join(", ", world.Mine.Select(thing => thing.Name))}; "
                    + $"theirs: {string.Join(", ", world.Opponents.Select(thing => thing.Name))}");
            }
    }

    [Theory]
    [InlineData("This creature can't block unless defending player controls an Island.")]
    [InlineData("This creature can't attack or block unless defending player controls an Island.")]
    [InlineData("This creature can't attack unless an opponent controls an Island this combat.")]
    [InlineData("This creature can't attack unless defending player controls an Island and pays {1}.")]
    [InlineData("This creature can't attack unless defending player has been dealt damage this turn.")]
    [InlineData("This creature can't attack if it attacked during your last turn.")]
    [InlineData("This creature can't attack unless you sacrifice a land.")]
    [InlineData("This creature can't attack alone.")]
    [InlineData("Enchanted creature can't attack unless defending player controls an Island.")]
    [InlineData("This creature can't attack or block unless you pay {1}.")]
    [InlineData("This creature can't block unless a creature died under your control this turn.")]
    [InlineData("This creature can't be blocked this turn.")]
    [InlineData("This creature can't be blocked except by Walls.")]
    [InlineData("This creature can't block alone.")]
    [InlineData("This creature can't attack or block this turn.")]
    [InlineData("This creature can't block if you control an untapped land. Draw a card.")]
    [InlineData("Enchanted creature can't be blocked as long as it's attacking alone.")]
    [InlineData("Equipped creature can't attack or block.")]
    [InlineData("Creatures you control can't be blocked as long as it's attacking alone.")]
    [InlineData("Another creature can't block unless you control a Vampire.")]
    [InlineData("As long as you control a Vampire, this creature can't block.")]
    [InlineData("This creature gets +1/+1 and can't block unless you control a Vampire.")]
    [InlineData("This creature can't attack or block unless its power is 2147483648 or greater.")]
    [InlineData("This creature can't block unless you control another creature with power 2147483648 or greater.")]
    public void ReaderRejectsNearMisses(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature" }, text));

    [Theory]
    [InlineData("This creature can't attack or block.", "attack-block")]
    [InlineData("Fixture can't attack or block unless you control another Giant.", "attack-block-unless;you control another Giant")]
    [InlineData("This creature can't block unless you control a Goblin or Orc.", "block-unless;you control a Goblin or Orc")]
    [InlineData("This creature can't block if you control an untapped land.", "block-if;you control an untapped land")]
    [InlineData("This creature can't be blocked as long as it's enchanted.", "unblockable-while;it's enchanted")]
    [InlineData("This creature can't be blocked if her power is 1 or less.", "unblockable-if;her power is 1 or less")]
    [InlineData("This creature can't attack or block unless you have max speed.", "attack-block-unless;you have max speed")]
    [InlineData("This creature can't attack unless you control another Giant.", "attack-unless;you control another Giant")]
    [InlineData("This creature can't attack unless defending player controls a snow land.",
        "attack-unless;defending player controls a snow land")]
    [InlineData("This creature can't attack if defending player controls an untapped land.",
        "attack-if;defending player controls an untapped land")]
    [InlineData("This creature can't attack unless defending player is poisoned.", "attack-unless;defending player is poisoned")]
    [InlineData("This creature can't attack unless there is a Mountain on the battlefield.",
        "attack-unless;there is a Mountain on the battlefield")]
    [InlineData("This creature can't attack unless there are five or more Islands on the battlefield.", "attack-unless;there are five or more Islands on the battlefield")]
    [InlineData("This creature can't attack unless you control more creatures than defending player.", "attack-unless;you control more creatures than defending player")]
    [InlineData("This creature can't attack unless you control two or more other Wolves.", "attack-unless;you control two or more other Wolves")]
    [InlineData("This creature can't block unless you control more creatures than attacking player.", "block-unless;you control more creatures than attacking player")]
    [InlineData("This creature can't be blocked as long as defending player controls an artifact.", "unblockable-while;defending player controls an artifact")]
    [InlineData("This creature can't be blocked as long as it's attacking.", "unblockable-while;it's attacking")]
    public void ReaderReadsEachShape(string text, string parameters) =>
        Assert.Equal(parameters, Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text }, text)?.Parameters);

    [Fact]
    public void AVehicleOrAnotherCardTypeIsNotRead() =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Artifact — Vehicle", OracleText = "This creature can't attack or block." },
            "This creature can't attack or block."));
}
