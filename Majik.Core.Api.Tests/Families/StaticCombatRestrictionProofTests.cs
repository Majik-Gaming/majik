using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticCombatRestrictionProof : WholeLineProof<StaticCombatRestrictionFamily>
{
    private sealed record Probe(string Card, bool Yours = false, CounterType? Counter = null,
        bool Aura = false, ManaColor[]? Colors = null);

    private static readonly Probe[] Probes =
    [
        new("Grizzly Bears"), new("Memnite"), new("Scathe Zombies"), new("Rumbling Baloth"),
        new("Merfolk of the Pearl Trident"), new("Merfolk of the Pearl Trident", Yours: true),
        new("Serra Angel"), new("Memnite", Colors: [ManaColor.White, ManaColor.Blue]),
        new("Grizzly Bears", Yours: true, Counter: CounterType.PlusOnePlusOne),
        new("Grizzly Bears", Counter: CounterType.PlusOnePlusOne),
        new("Grizzly Bears", Counter: CounterType.MinusOneMinusOne),
        new("Grizzly Bears", Yours: true, Counter: CounterType.MinusOneMinusOne),
        new("Grizzly Bears", Counter: CounterType.Stun), new("Grizzly Bears", Aura: true),
    ];

    private static bool Matches(string subject, Probe probe) => subject switch
    {
        "Creatures" => true,
        "Beasts" => probe.Card == "Rumbling Baloth",
        "Blue creatures you control" => probe.Yours && probe.Card == "Merfolk of the Pearl Trident",
        "Black creatures" => probe.Card == "Scathe Zombies",
        "White creatures and blue creatures" => probe.Card is "Merfolk of the Pearl Trident" or "Serra Angel" || probe.Colors is not null,
        "Creatures you control with +1/+1 counters on them" => probe.Yours && probe.Counter == CounterType.PlusOnePlusOne,
        "Creatures your opponents control with counters on them" => !probe.Yours && probe.Counter is not null,
        "Creatures your opponents control with -1/-1 counters on them" => !probe.Yours && probe.Counter == CounterType.MinusOneMinusOne,
        "Creatures that are enchanted" => probe.Aura,
        _ => throw new InvalidOperationException(subject),
    };

    protected override CardEntity Host(LineReading node) => new() { Name = "Fixture", TypeLine = "Enchantment" };

    public override void Arrange(LineReading node, Scene scene)
    {
        var parts = node.Parameters.Split(';');
        var expected = new List<(bool Attack, bool Block, bool BeBlocked)>();
        foreach (var probe in Probes)
        {
            var match = Matches(parts[0], probe);
            expected.Add((match && parts[1] == "attack or block", match && parts[1] != "be blocked", match && parts[1] == "be blocked"));
        }
        scene.Facts["Expected"] = expected;
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Enchantment("Fixture", "{1}");
        if (!omitLine) definition = definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition, scene.You));
        var effects = game.Services.Effects;
        var observed = new List<(bool Attack, bool Block, bool BeBlocked)>();
        foreach (var probe in Probes)
        {
            var controller = probe.Yours ? game.Alice : game.Bob;
            var creature = (Permanent)game.Place(controller, probe.Card);
            if (probe.Aura) ((Permanent)game.Place(controller, "Rancor")).AttachTo(creature);
            if (probe.Counter is { } counter) CountersService.Add(creature, counter, 1);
            if (probe.Colors is { } colors) effects.Register(ColorEffects.BecomesColors(creature, colors));
            observed.Add((effects.HasRestriction(creature, CombatRestriction.CannotAttack),
                effects.HasRestriction(creature, CombatRestriction.CannotBlock),
                effects.HasRestriction(creature, CombatRestriction.CannotBeBlocked)));
        }
        scene.Facts["Observed"] = observed;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) => Assert.Equal(
        (List<(bool, bool, bool)>)scene.Facts["Expected"]!, (List<(bool, bool, bool)>)scene.Facts["Observed"]!);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        foreach (var subject in PoolReadings.Select(r => r.Parameters.Split(';')[0]).Distinct().Where(s => s != parts[0]))
            yield return node with { Parameters = $"{subject};{parts[1]}" };
        foreach (var clause in new[] { "block", "be blocked", "attack or block" }.Where(c => c != parts[1]))
            yield return node with { Parameters = $"{parts[0]};{clause}" };
    }
}

[Trait("Category", "Guard")]
public sealed class StaticCombatRestrictionProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + StaticCombatRestrictionFamily.FamilyName;
    private static readonly StaticCombatRestrictionFamily Family = new();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task EveryPoolReadingRoundTripsAndProhibitsOnlyItsPrintedGroup()
    {
        var proof = new StaticCombatRestrictionProof();
        Assert.Equal(10, proof.PoolReadings.Count());
        var cards = StaticCombatRestrictionInAGameTests.Readings.Select(r => (string)r[0]).ToArray();
        Assert.Equal(cards.Where(c => c != "Kulrath Knight").Order(), proof.CardsIn("").Order());
        foreach (var card in cards)
        {
            var entity = EmbeddedCardRepository.Shared.GetByName(card)!;
            var line = Assert.Single(PrintedLines.Of(entity), l => Family.Read(entity, l.Text) is not null);
            var reading = Family.Read(entity, line.Text)!;
            Assert.Equal(line.Text, Family.TryRender(reading));
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading), entity));
            await ProofRunner.For(proof).Baseline(reading);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AllNineCompleteCardsPassThePlayerDeckGate(int seats)
    {
        var playable = new[] { "Bedlam", "Deepchannel Mentor", "Frenetic Raptor", "Herald of Secret Streams", "Light of Day",
            "Magistrate's Veto", "Razorjaw Oni", "Song of Serenity", "Spitting Dilophosaurus" };
        using var game = new Majik.TestSupport.TestGame(alice: new(Deck: playable), carol: seats == 3 ? new() : null, playersGame: true);
        Assert.All(game.Alice.Zones.Library.GetCards(), card => Assert.True(CardImplementation.IsPlayable(card, out var why), why));
        Assert.False(CardImplementation.IsPlayable("Kulrath Knight", out _));
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Wording = "an opponent")]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public Task SourceLeaves() => new StaticCombatRestrictionInAGameTests().MentorStopsLateMerfolkUntilItLeavesOrLosesTheAbility(true);

    private Task Sweep(Variant variant) => new StaticCombatRestrictionProof().Sweep("", variant,
        (name, cell) => StaticCombatRestrictionInAGameTests.Play(name, cell), output,
        (name, cell) => StaticCombatRestrictionInAGameTests.Play(name, cell, omitLine: true));

    [Fact]
    public async Task TheProofRejectsEveryChangedReadingAndOmittedLine()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        Assert.Empty(await FamilyAudit.Mutations([family]));
        Assert.Empty(await FamilyAudit.LineRemovals([family]));
    }

    [Theory]
    [InlineData("Creatures can't block this turn.")]
    [InlineData("Creatures can't block unless their controller pays {1}.")]
    [InlineData("Creatures can't block more than one creature.")]
    [InlineData("Creatures block if able.")]
    [InlineData("Creatures can't block. Draw a card.")]
    [InlineData("Blue creatures and can't block.")]
    [InlineData("Creatures can't be blocked by Beasts.")]
    [InlineData("Enchanted creature can't attack or block.")]
    [InlineData("Choose one —\n• Creatures can't block.")]
    [InlineData("As long as this creature is tapped, creatures can't block.")]
    [InlineData("Create a token with \"Creatures can't block.\"")]
    public void ReaderRefusesNearMisses(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment" }, text));
}
