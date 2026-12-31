using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticDoesNotUntapProof : WholeLineProof<StaticDoesNotUntapFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture",
        TypeLine = node.Parameters.StartsWith("Equipped", StringComparison.Ordinal) ? "Artifact — Equipment" : "Enchantment — Aura",
    };

    internal static (string Held, string? Free) Subjects(string subject) => subject switch
    {
        "~" => ("source", "Grizzly Bears"),
        "Equipped creature" or "Enchanted creature" or "Enchanted creature unless that player is the monarch"
            => ("Grizzly Bears", "Grizzly Bears"),
        "Enchanted artifact" => ("Memnite", "Memnite"),
        "Enchanted permanent" or "Enchanted land" => ("Forest", "Forest"),
        "Creatures" => ("Grizzly Bears", "Forest"),
        "Blue creatures" => ("Merfolk of the Pearl Trident", "Hill Giant"),
        "Red creatures" => ("Hill Giant", "Merfolk of the Pearl Trident"),
        "Creatures with flying" => ("Serra Angel", "Hill Giant"),
        "Creatures without flying" => ("Hill Giant", "Serra Angel"),
        "Creatures with power 1 or less" => ("Memnite", "Grizzly Bears"),
        "Creatures with power 3 or greater" => ("Hill Giant", "Grizzly Bears"),
        "Nonwhite creatures with power 3 or greater" => ("Hill Giant", "Serra Angel"),
        "Islands" => ("Island", "Forest"),
        "Lands" => ("Forest", "Grizzly Bears"),
        "Legendary creatures" => ("Isamaru, Hound of Konda", "Grizzly Bears"),
        "Mercenaries" => ("Mercenary", "Grizzly Bears"),
        "Nonbasic lands" => ("Command Tower", "Forest"),
        "Nonland permanents" => ("Sol Ring", "Forest"),
        "Permanents" => ("Forest", null),
        "Snow permanents" => ("Snow-Covered Forest", "Forest"),
        _ => throw new ArgumentException(subject),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts["Subject"] = node.Parameters;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var subject = (string)scene.Facts["Subject"]!;
        var definition = CardDefinition.Enchantment("Fixture", "{1}");
        if (!omitLine) definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var active = subject == "~" ? game.Alice : game.Bob;
        var host = SetUp(game, source, active, subject);
        await game.RunTurnAsync(active);
        scene.Facts["Held"] = host.Held.IsTapped;
        scene.Facts["Free"] = host.Free?.IsTapped == true;
    }

    internal static (Permanent Held, Permanent? Free) SetUp(TestGame game, Permanent source, Player active, string subject)
    {
        var (held, free) = Subjects(subject);
        var target = held switch
        {
            "source" => source,
            "Mercenary" => game.Place(active, new Creature("Mercenary", "1", 1, 1, subtypes: [CardSubtype.Mercenary])),
            _ => (Permanent)game.Place(active, held),
        };
        if (subject.StartsWith("Enchanted", StringComparison.Ordinal) || subject.StartsWith("Equipped", StringComparison.Ordinal))
            source.AttachTo(target);
        if (subject == "Enchanted creature unless that player is the monarch")
            game.Game.BecomeMonarch(game.Alice); // CR 726.5. A player other than the host's controller holds the crown.
        var control = free is null ? null : (Permanent)game.Place(active, free);
        target.Tap();
        control?.Tap();
        return (target, control);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        Assert.True((bool)scene.Facts["Held"]!, node.Parameters);
        Assert.False((bool)scene.Facts["Free"]!, node.Parameters);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters == "~" ? "Islands" : "~" };
    }
}

/// <summary>CR 502.3, 604.1. Play every reading with a matching and, where possible, a
/// nonmatching permanent. Repeat the rule on the deck-built cards, on copies and after control
/// changes. Cards still missing other abilities receive no whole-card claim.</summary>
[Trait("Category", "Guard")]
[PlaysFamily(StaticDoesNotUntapFamily.FamilyName)]
public sealed class StaticDoesNotUntapProofTests(ITestOutputHelper output)
{
    private const string Id = "line." + StaticDoesNotUntapFamily.FamilyName;
    private static readonly StaticDoesNotUntapFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.Plain));

    internal static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || card.Name is "Mana Vault" or "Nettle Sentinel";

    internal static bool Enchants(CardEntity card) => Selects(card)
        && PrintedLines.Of(card).Any(line => Family.Read(card, line)?.Parameters.StartsWith("Enchanted", StringComparison.Ordinal) == true);

    [Fact]
    [ProvesFamily(Id, Scenario.Baseline)]
    public async Task EveryReadingHoldsOnlyItsSubject()
    {
        var proof = ProofRunner.For(new StaticDoesNotUntapProof());
        Assert.Equal(22, proof.PoolReadings.Count);
        foreach (var reading in proof.PoolReadings.Cast<LineReading>())
        {
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading)));
            await proof.Baseline(reading);
            Assert.True(await proof.KillsLineRemoval(reading), reading.Parameters);
            foreach (var mutation in proof.Mutations(reading))
                Assert.True(await proof.Kills(reading, mutation), reading.Parameters);
            using var four = TestGame.AtLeastSeats(4);
            await proof.Baseline(reading);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEnchantedLandIsTheSelectedHost(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        const string text = "Enchanted land doesn't untap during its controller's untap step.";
        var row = new CardEntity { Name = "Fixture", TypeLine = "Enchantment — Aura", OracleText = text };
        var reading = Assert.IsType<LineReading>(Family.Read(row, text));
        await ProofRunner.For(new StaticDoesNotUntapProof()).Baseline(reading);
    }

    [Fact]
    public void EveryPoolLineRendersAndWritesTheSameSelector()
    {
        var occurrences = from row in FamilyCards.PoolLines()
                          from line in row.Lines
                          let reading = Family.Read(row.Card, line)
                          where reading is not null
                          select (row.Card, line, reading);
        var count = 0;
        foreach (var (card, line, reading) in occurrences)
        {
            count++;
            Assert.True(LineText.Prints(Family.TryRender(reading)!, line.RecordText, card), card.Name);
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
            var frame = Assert.Single(Family.Define(reading)!.Value);
            var call = ((IAbilitySourceWriter)Family).TryWriteAbility(frame, card.Name);
            Assert.NotNull(call);
            Assert.Contains("StaticDoesNotUntap(", call.Value.Call);
            Assert.Equal(line.Text.Contains("monarch", StringComparison.Ordinal), call.Value.Call.Contains("YouAreTheMonarch", StringComparison.Ordinal));
        }
        Assert.Equal(117, count);
    }

    [Theory]
    [InlineData("Enchanted creature doesn't untap during your untap step.")]
    [InlineData("Enchanted creature doesn't untap during its controller's next untap step.")]
    [InlineData("Enchanted permanent doesn't untap during its controller's untap step and its activated abilities can't be activated.")]
    [InlineData("This Aura doesn't untap during its controller's untap step.")]
    [InlineData("Islands don't untap during your untap step.")]
    [InlineData("Enchanted creature doesn't untap during its controller's untap step unless you're the monarch.")]
    [InlineData("As long as you control a Forest, enchanted creature doesn't untap during its controller's untap step.")]
    public void RefusesAnotherStepOrAnUnreadClause(string line) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment — Aura", OracleText = line }, line));

    [Fact, ProvesFamily(Id, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Id, Scenario.ControlChange)]
    public Task ChangeController() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Id, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Id, Scenario.LastKnownInformation)]
    public Task SourceLeaves() => new StaticDoesNotUntapInAGameTests().OnlyALiveAbilityOnTheSameObjectApplies("leave", 2);

    private Task Sweep(Variant variant) => new StaticDoesNotUntapProof().Sweep("", variant,
        (name, cell) => Play(name, cell), output, (name, cell) => Play(name, cell, omit: true));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryClaimedCardUsesTheLiveRule(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        foreach (var card in Family.PlayedCards()) await Play(card, Variant.Plain);
    }

    // CR 303.4a, 702.5, 704.5m. Check the complete cast offer, including the other
    // color or type in a disjunction, and a near miss. Then change the host's status.
    internal static async Task CastAura(CardEntity row)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var aura = (Permanent)game.Place(game.Alice, row.Name, ZoneType.Hand);
        var red = (Permanent)game.Place(game.Bob, "Hill Giant");
        var green = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blue = (Permanent)game.Place(game.Bob, "Merfolk of the Pearl Trident");
        var artifact = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.Place(game.Alice, "Forest");
        red.Tap();
        artifact.Tap();
        Permanent[] legal = AuraEnchant.Clause(row.OracleText) switch
        {
            "creature" => [red, green, blue],
            "artifact" => [artifact],
            "artifact or creature" => [artifact, red, green, blue],
            "red or green creature" => [red, green],
            "tapped creature" => [red],
            "creature without flying" => [red, green, blue],
            "creature with power 3 or less" => [red, green, blue],
            _ => throw new InvalidOperationException(row.Name),
        };
        var host = legal[0];
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        Assert.Equal(legal.Length, offered.Count);
        Assert.All(legal, card => Assert.Contains(card, offered));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        await game.RunTurnAsync(game.Bob);
        Assert.True(host.IsTapped);
        host.Untap();
        await game.ResolveAsync();
        Assert.Equal(AuraEnchant.Clause(row.OracleText) == "tapped creature" ? ZoneType.Graveyard : ZoneType.Battlefield, aura.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryAuraTargetsOnlyItsPrintedSet(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        foreach (var name in Family.PlayedCards())
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            if (Enchants(row)) await CastAura(row);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReleasedCardsHaveAllTheirLinesProved(int seats)
    {
        var names = Family.PlayedCards().Where(name => NamedCardFactory.DeclaredDefinitionOf(name) is not null).ToList();
        Assert.Contains("Choke", names);
        foreach (var name in names)
        {
            Assert.True(CardImplementation.IsPlayable(name, out var reason), $"{name}: {reason}");
            if (seats == 2) await WholeCards.WholeCards.Play(name);
            else await WholeCards.WholeCards.PlayAtFourSeats(name);
        }
    }

    private static async Task Play(string name, Variant variant, bool omit = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var subject = Assert.Single(Family.LinesOf(name)).Reading.Parameters;
        Permanent source;
        Permanent held;
        Permanent? free;
        if (subject.StartsWith("Enchanted", StringComparison.Ordinal))
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var target = AuraEnchant.Clause(row.OracleText) switch
            {
                "artifact" or "artifact or creature" => "Sol Ring",
                "red or green creature" => "Hill Giant",
                _ => "Grizzly Bears",
            };
            held = (Permanent)game.Place(table.Foe, target);
            free = (Permanent)game.Place(table.Foe, target);
            held.Tap();
            free.Tap();
            source = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, table.Owner, auraEntry: AuraEntry.AttachedTo(held));
            if (variant == Variant.Copy)
            {
                var copy = Assert.Single(TokenFactory.CreateCopies(source, table.You, 1, game.Services.Zones,
                    auraEntry: AuraEntry.AttachedTo(held)));
                game.Leave(source, ZoneType.Graveyard);
                source = copy;
            }
            else if (variant == Variant.ControlChange) source.ChangeController(table.You);
            await game.ResolveAsync();
            Assert.Same(held, source.AttachedTo);
            // CR 726.3: an Aura taken after its entry triggered has crowned its first controller, who here controls the
            // host; "unless that player is the monarch" would then rightly untap it, so the taker takes the crown.
            if (game.Game.Monarch is { } monarch && monarch == held.Controller)
                using (game.Game.EnterScope()) game.Game.BecomeMonarch(table.You);
        }
        else
        {
            ControlStateEventGame.SustainForOtherLines(game, name);
            source = table.Put(name);
            (held, free) = StaticDoesNotUntapProof.SetUp(game, source, subject == "~" ? table.You : table.Foe, subject);
        }
        Assert.Same(table.You, source.Controller);
        if (omit) game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        await game.RunTurnAsync(held.Controller!);
        Assert.True(held.IsTapped, name);
        Assert.False(free?.IsTapped == true, name);
    }
}
