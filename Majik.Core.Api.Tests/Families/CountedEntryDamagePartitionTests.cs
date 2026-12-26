using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>An independently arranged game for a counted damage line. A match deals its controller's current count,
/// even after the entry that triggered it has left (CR 603.6a, 608.2h).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountedEntryDamagePartitionTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = CountedEntryDamagePartition.Name;
    private sealed record Entry(CardSubtype Subtype, bool OrSelf);

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingUsesItsPrintedDealerAndCount(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task TheControllerWhoGetsTheAbilityCountsTheirOwnPermanents() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task TheThirdSeatCountsOnlyItsOwnPermanents() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ATokenCopyUsesItsOwnEntryAndController() => Sweep(Variant.Copy);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheDepartedDealerUsesItsLastKnownLifelinkAndTheCurrentCount(LineReading reading)
    {
        using var game = new TestGame();
        await PlayDefinition(game, PrintedEntry(reading), TriggeredLineFamily.Frame(reading), leaves: true);
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task DamageDoublingChangesTheCountedHitOnce(LineReading reading)
    {
        using var game = new TestGame();
        await PlayDefinition(game, PrintedEntry(reading), TriggeredLineFamily.Frame(reading), doubleDamage: true);
    }

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheLineOrChangingItsCountOrTargetFailsTheProof(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.Contains(mutations, mutant => TriggeredLineProof.Line(mutant).Contains("target creature", StringComparison.Ordinal));
        Assert.Contains(mutations, mutant => TriggeredLineProof.Line(mutant).Contains("on the battlefield", StringComparison.Ordinal));
        var bird = Assert.Single(mutations, mutant => TriggeredLineProof.Line(mutant).Contains("Birds you control", StringComparison.Ordinal));
        await runner.Baseline(bird);
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private Task Sweep(Variant variant) => new TriggeredLineProof().Sweep(Partition, variant, TriggeredLineProofTests.Plays, output);

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
            PlayDefinition(game, PrintedEntry(printed), frame);

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card).ToArray();
            var line = lines.Single(line => line.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal));
            TriggeredLineProofTests.IsolatePrintedTrigger(game, line, lines);
            return PlayEntry(game, table.You, table.Foe, PrintedEntry(line.Reading),
                () => TriggeredLineProofTests.Entry(game, table, card), () => table.Put(card));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            var count = line.LastIndexOf("^ where X is the number of ", StringComparison.Ordinal);
            yield return line[..count] + ".";
            yield return line.Replace("any target", "target creature", StringComparison.Ordinal);
            yield return line.Replace(" you control.", " on the battlefield.", StringComparison.Ordinal);
            yield return line.Replace("Dragon", "Bird", StringComparison.Ordinal);
        }
    }

    private static Entry PrintedEntry(LineReading reading)
    {
        var line = TriggeredLineProof.Line(reading);
        var entry = TriggeredLineGames.EntryOf(line[..line.IndexOf(", ", StringComparison.Ordinal)])!;
        return new Entry(Enum.Parse<CardSubtype>(entry.Noun), entry.OrSelf);
    }

    private static Task PlayDefinition(TestGame game, Entry entry, TriggeredAbilityDef? frame,
        bool leaves = false, bool doubleDamage = false)
    {
        var you = game.Alice;
        var definition = CardDefinition.Creature("Fixture Source", "", 3, 8);
        if (entry.OrSelf) definition.WithSubtype(entry.Subtype);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)DefinitionBuild.Build(definition.Build(), you);
        return PlayEntry(game, you, game.Bob, entry, () => game.Enter(you, source), () => game.Place(you, source),
            leaves, doubleDamage);
    }

    private static async Task PlayEntry(TestGame game, Player you, Player foe, Entry entry,
        Func<Permanent> enterSource, Func<Permanent> placeSource, bool leaves = false, bool doubleDamage = false)
    {
        var subtype = entry.Subtype;
        game.Place(you, Creature(you, subtype, "Earlier"));
        game.Place(foe, Creature(foe, subtype, "Opposing permanent"));
        game.Place(you, "Grizzly Bears");
        var events = game.Record<DamageDealtEvent>();
        if (doubleDamage) game.Services.Replacements.Register(new DamageDoubleReplacement(intent => intent.SourceController == you));
        game.Script(you).QueueTargets([foe]);

        Permanent source;
        Permanent dealer;
        if (entry.OrSelf)
        {
            dealer = source = enterSource();
        }
        else
        {
            source = placeSource();
            dealer = game.Enter(you, Creature(you, subtype, "Entrant"));
        }

        game.Enter(foe, Creature(foe, subtype, "Opposing entrant"));
        game.Enter(you, "Grizzly Bears");
        var dealerObject = dealer.Ref;
        if (leaves)
        {
            game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
            game.Leave(dealer, ZoneType.Exile);
            if (!ReferenceEquals(source, dealer)) game.Leave(source, ZoneType.Exile);
        }

        var life = foe.LifeTotal;
        var yourLife = you.LifeTotal;
        await game.ResolveAsync();

        var amount = (leaves ? 1 : 2) * (doubleDamage ? 2 : 1);
        var hit = events.Should().ContainSingle(e => e.TargetPlayer == foe).Subject;
        events.Should().ContainSingle("only the controlled, matching entry fires");
        hit.SourceCard.Should().BeSameAs(dealer);
        hit.ExplicitSource!.Object.Should().Be(dealerObject);
        hit.Amount.Should().Be(amount);
        foe.LifeTotal.Should().Be(life - amount);
        if (leaves) you.LifeTotal.Should().Be(yourLife + amount, "the departed dealer still had lifelink");
    }

    private static Permanent Creature(Player owner, CardSubtype subtype, string name) =>
        (Permanent)DefinitionBuild.Build(CardDefinition.Creature(name, "{R}", 1, 6).WithSubtype(subtype).Build(), owner);
}
