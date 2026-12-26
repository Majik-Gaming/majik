using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.BlockingRestrictionInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class BlockingRestrictionProof : WholeLineProof<BlockingRestrictionFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self == "This creature" ? "Fixture Bird" : node.Self!,
        TypeLine = "Creature — Bird",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var def = CardDefinition.Creature(Host(node).Name, "{U}", 1, 1).WithKeyword("Flying");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!) def.WithAbility(ability);
        scene.Facts["result"] = Probe(game, game.Place(game.Alice, (Permanent)DefinitionBuild.Build(def, game.Alice)), game.Bob);
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        Assert.Equal(Expected(node.Parameters), scene.Facts["result"]);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        new[] { "unblockable", "cant-block", "block-only-flyers", "cant-block,unblockable" }
            .Where(value => value != node.Parameters).Select(value => node with { Parameters = value });

    internal static (bool BlocksGround, bool BlocksFlying, bool CanBeBlocked) Expected(string parameters) => parameters switch
    {
        "unblockable" => (true, true, false),
        "cant-block" => (false, false, true),
        "block-only-flyers" => (false, true, true),
        "cant-block,unblockable" => (false, false, false),
        _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
    };

    internal static (bool BlocksGround, bool BlocksFlying, bool CanBeBlocked) Probe(TestGame game, Permanent source, Player foe)
    {
        var ground = Put(game, foe, "Grizzly Bears");
        var flyer = Put(game, foe, "Welkin Tern");
        var wall = Put(game, foe, "Giant Spider");
        return (Allowed(ground, source), Allowed(flyer, source), Allowed(source, wall));

        bool Allowed(Permanent attacker, Permanent blocker) =>
            Request(game, blocker.Controller!, attacker).Check(new BlockPlan([new(blocker, attacker)])) is null;
    }
}

[Trait("Category", "Guard")]
public sealed class BlockingRestrictionProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + BlockingRestrictionFamily.FamilyName;
    private static readonly BlockingRestrictionFamily Family = new();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline()
    {
        var proof = new BlockingRestrictionProof();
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
    public void LastKnownInformation() => new BlockingRestrictionInAGameTests().PrintedRestrictionsSurviveControlChangesCopiesAndARebuild();

    private Task Sweep(Variant variant) =>
        new BlockingRestrictionProof().Sweep("", variant, (card, cell) => Plays(card, cell), output,
            (card, cell) => Plays(card, cell, omitLine: true));

    internal static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var card = table.Put(name);
        var reading = Assert.Single(Family.LinesOf(name)).Reading;
        foreach (var ability in Family.Define(reading)!.Value.Cast<Majik.Core.Layers.AbilityDef.Keyword>())
        {
            if (omitLine) FamilyAudit.RemoveKeyword(game, card, ability.Name);
            else Assert.Single(card.Abilities.OfType<KeywordAbility>(), k => k.Keyword == ability.Name);
        }
        // Isolate the restriction from the card's other printed evasion and keyword abilities.
        var effects = game.Services.Effects;
        foreach (var keyword in card.Abilities.OfType<KeywordAbility>().Where(k => k.Keyword is not
                     (CombatAbilities.Unblockable or CombatAbilities.CantBlock or CombatAbilities.CanBlockOnlyFlying)).ToArray())
            effects.Register(AbilityEffects.RemoveUntilEndOfTurn(card, keyword.Keyword));
        effects.Register(AbilityEffects.Grant(card, "Flying"));
        Assert.Equal(BlockingRestrictionProof.Expected(reading.Parameters), BlockingRestrictionProof.Probe(game, card, table.Foe));
        if (variant == Variant.ThreeSeats)
            Assert.DoesNotContain(card, CombatDeclarationRules.EligibleBlockers(Assert.Single(table.Bystanders), effects));
        return Task.CompletedTask;
    }

    [Fact]
    public void EveryReadingRoundTrips()
    {
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines.Select(line =>
            (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).ToArray();
        Assert.Equal(4, hits.Select(hit => hit.Reading!.Parameters).Distinct().Count());
        foreach (var hit in hits)
        {
            Assert.Equal(hit.Line.Text, Family.TryRender(hit.Reading!));
            Assert.Equal(hit.Reading, Family.Uncite(Family.Cite(hit.Reading!), hit.Card));
        }
        string[] named =
        [
            "Etrata, the Silencer", "Gríma, Saruman's Footman", "Red Ghost, Intangible Genius", "The Destined Thief",
            "The Mindskinner", "Trelane, Squire of Gothos", "Ukkima, Stalking Shadow", "Willie Lumpkin, Postman",
            "Feldon, Ronom Excavator", "Francisco, Fowl Marauder", "Norin, Swift Survivalist", "Ozox, the Clattering King",
            "Skrelv, Defector Mite",
        ];
        foreach (var name in named)
            Assert.Contains(hits, hit => hit.Card.Name == name && hit.Reading!.Self != "This creature");
        Assert.DoesNotContain(hits, hit => hit.Card.Name == "Hada Spy Patrol" || hit.Card.Faces.Count > 0);
        Assert.All(new[] { CombatAbilities.Unblockable, CombatAbilities.CantBlock, CombatAbilities.CanBlockOnlyFlying },
            marker => Assert.False(KeywordNames.TryCanonical(marker, out _)));
    }

    [Theory]
    [InlineData("This creature can't block alone.")]
    [InlineData("This creature can't block this turn.")]
    [InlineData("This creature can't block creatures with power 2 or greater.")]
    [InlineData("This creature can't be blocked by more than one creature.")]
    [InlineData("This creature can't be blocked except by Humans.")]
    [InlineData("Enchanted creature can't block.")]
    [InlineData("Create a token with \"This token can't block.\"")]
    [InlineData("This creature can't block. Draw a card.")]
    public void ReaderRejectsOtherRestrictionsAndQuotedText(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature" }, text));

    [Theory]
    [InlineData("Changeling Outcast", CombatAbilities.CantBlock)]
    public void RebindingLeavesOneMarker(string name, string marker)
    {
        using var game = new TestGame();
        var card = Put(game, game.Alice, name);
        KeywordBinder.Bind(card, EmbeddedCardRepository.Shared.GetByName(name)!, game.Alice, game.Services.Effects);
        Assert.Single(card.Abilities.OfType<KeywordAbility>(), a => a.Keyword == marker);
    }

    public static TheoryData<string> Unlocks() => new()
    {
        "Azorius Knight-Arbiter", "Blighted Agent", "Dimir Infiltrator", "Invisible Stalker", "Jhessian Infiltrator",
        "Latch Seeker", "Mist-Cloaked Herald", "Phantom Ninja", "Phantom Warrior", "Plasma Elemental", "Slither Blade",
        "Storm Fleet Sprinter", "Tidal Kraken", "Triton Shorestalker",
    };

    [Theory]
    [MemberData(nameof(Unlocks))]
    public void EachPinnedUnlockHasACompleteRecord(string name)
    {
        var record = CardRecords.All[name];
        Assert.Contains(record.Lines, line => line.Line == 0 && line.IsProved);
        Assert.All(record.Lines, line => Assert.True(line.IsProved, $"{name} line {line.Line}"));
        var line = Assert.Single(Family.LinesOf(name));
        Assert.Equal(Family.Cite(line.Reading), Assert.Single(record.Lines.Single(l => l.Line == line.Line).ProvedBy));
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared));
    }
}
