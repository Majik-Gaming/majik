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

    [Theory]
    [MemberData(nameof(Cards))]
    public Task PrintedCard(string name) => Plays(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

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
    private static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        var reading = Assert.Single(Family.LinesOf(name)).Reading;
        var expected = new List<string>();
        var observed = new List<string>();
        foreach (var world in ConditionalCombatRestrictionProof.Worlds)
        {
            using var game = Table.New(variant);
            var table = Table.Of(game);
            var card = table.Put(name);
            var effects = game.Services.Effects;
            if (omitLine) effects.Register(AbilityEffects.LoseAll(card));
            // Flying and the like would answer for the blocks: the rule is asked about alone.
            foreach (var keyword in card.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>().ToArray())
                effects.Register(AbilityEffects.RemoveUntilEndOfTurn(card, keyword.Keyword));
            effects.Register(AbilityEffects.Grant(card, "Reach"));
            var host = new Thing(name, "creature",
                $"{string.Join(' ', card.GetEffectiveSubtypes())} {world.HostSubtype}".Trim(),
                (world.Power ?? card.GetEffectivePower()) + world.Counters);
            expected.Add(ConditionalCombatRestrictionProof.Line(world,
                ConditionalCombatRestrictionProof.Expected(reading.Parameters, host, world)));
            observed.Add(ConditionalCombatRestrictionProof.Line(world,
                ConditionalCombatRestrictionProof.Observe(game, table.You, table.Foe, card, world)));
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
            Assert.Equal(hit.Line.Text, Family.TryRender(hit.Reading!));
            Assert.Equal(hit.Reading, Family.Uncite(Family.Cite(hit.Reading!), hit.Card));
        }

        Assert.DoesNotContain(hits, hit => hit.Card.Faces.Count > 0);
        foreach (var form in new[]
        {
            "attack-block", "attack-block-unless;", "block-unless;", "block-if;", "unblockable-while;", "unblockable-if;",
        })
            Assert.Contains(hits, hit => hit.Reading!.Parameters.StartsWith(form, StringComparison.Ordinal));
    }

    // Every changed reading is told apart by the games, and a card without the line fails them.
    [Fact]
    public async Task TheAuditKillsEveryChangedReadingAndOmittedLine()
    {
        var proof = new ConditionalCombatRestrictionProof();
        foreach (var (printed, taken) in new[]
        {
            ("block-unless;you control another Minotaur", "block-if;you control another Minotaur"),
            ("unblockable-while;you control no other creatures", "unblockable-while;you control no other artifacts"),
            ("block-if;you control an untapped land", "block-if;you control a land"),
            ("block-unless;you control a Vampire", "block-unless;you control another Vampire"),
        })
        {
            var reading = proof.PoolReadings.Single(r => r.Parameters == printed);
            Assert.Contains(proof.Mutations(reading), mutant => mutant.Parameters == taken);
        }

        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        Assert.Empty(await FamilyAudit.Mutations([family]));
        Assert.Empty(await FamilyAudit.LineRemovals([family]));
    }

    // Random boards against the judge written from the words (CR 508.1c, 509.1b).
    [Fact]
    public void RandomBoardsAgreeWithTheWordsOfEveryPrintedCondition()
    {
        var proof = new ConditionalCombatRestrictionProof();
        var random = new System.Random(6269);
        var things = ConditionalCombatRestrictionProof.Worlds.SelectMany(w => w.Mine).Distinct().ToArray();
        foreach (var reading in proof.PoolReadings)
            for (var board = 0; board < 25; board++)
            {
                Thing[] Some() => [.. things.Where(_ => random.Next(8) == 0)];
                var world = new World($"board {board}", Some(), Some())
                {
                    Counters = random.Next(8),
                    Attached = new[] { "", "Equipment", "Aura" }[random.Next(3)],
                    Attacking = random.Next(2) == 0,
                    Speed = random.Next(5),
                };
                using var game = new TestGame();
                var def = Core.Definitions.CardDefinition.Creature("Fixture Bird", "{4}", 4, 4)
                    .WithSubtype(Core.Cards.Types.CardSubtype.Bird);
                var host = (Permanent)game.Place(game.Alice,
                    (Permanent)Core.Definitions.DefinitionBuild.Build(def, game.Alice));
                var entity = new CardEntity { Name = "Fixture Bird", TypeLine = "Creature — Bird" };
                ConditionalCombatRestrictionFamily.Give(reading with { Self = "This creature" }, entity, host,
                    game.Services.Effects, 1, "rule");
                var facts = new Thing("Fixture", "creature", "Bird", 4 + world.Counters);
                Assert.Equal(
                    ConditionalCombatRestrictionProof.Line(world,
                        ConditionalCombatRestrictionProof.Expected(reading.Parameters, facts, world)) + $" [{reading.Parameters}]",
                    ConditionalCombatRestrictionProof.Line(world,
                        ConditionalCombatRestrictionProof.Observe(game, game.Alice, game.Bob, host, world)) + $" [{reading.Parameters}]");
            }
    }

    [Theory]
    [InlineData("This creature can't attack unless you control another Giant.")]
    [InlineData("This creature can't attack or block unless you pay {1}.")]
    [InlineData("This creature can't block unless you control two or more other Wolves.")]
    [InlineData("This creature can't block unless a creature died under your control this turn.")]
    [InlineData("This creature can't block unless you control more creatures than attacking player.")]
    [InlineData("This creature can't be blocked as long as defending player controls an artifact.")]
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
    [InlineData("This creature can't be blocked as long as it's attacking.")]
    [InlineData("This creature can't block unless it's enchanted or equipped.")]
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
    public void ReaderReadsEachShape(string text, string parameters) =>
        Assert.Equal(parameters, Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature" }, text)?.Parameters);

    [Fact]
    public void AVehicleOrAnotherCardTypeIsNotRead() =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Artifact — Vehicle" },
            "This creature can't attack or block."));
}
