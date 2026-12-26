using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticCombatRestrictionProof : WholeLineProof<StaticCombatRestrictionFamily>
{
    private sealed record Probe(string Card, bool Yours = false, CounterType? Counter = null,
        bool Aura = false, ManaColor[]? Colors = null, CardSubtype? AddedType = null);

    private static readonly Probe[] Probes =
    [
        new("Grizzly Bears"), new("Memnite"), new("Scathe Zombies"), new("Rumbling Baloth"),
        new("Merfolk of the Pearl Trident"), new("Merfolk of the Pearl Trident", Yours: true),
        new("Serra Angel"), new("Memnite", Colors: [ManaColor.White, ManaColor.Blue]),
        new("Wall of Omens"),
        new("Grizzly Bears", Yours: true, Counter: CounterType.PlusOnePlusOne),
        new("Grizzly Bears", Counter: CounterType.PlusOnePlusOne),
        new("Grizzly Bears", Counter: CounterType.MinusOneMinusOne),
        new("Grizzly Bears", Yours: true, Counter: CounterType.MinusOneMinusOne),
        new("Grizzly Bears", Counter: CounterType.Stun), new("Grizzly Bears", Aura: true),
        new("Memnite", Yours: true, AddedType: CardSubtype.Sculpture),
        new("Memnite", AddedType: CardSubtype.Sculpture),
    ];

    private static bool Matches(string subject, Probe probe) => subject switch
    {
        "Creatures" => true,
        "Beasts" => probe.Card == "Rumbling Baloth",
        "Sculptures you control" => probe.Yours && probe.AddedType == CardSubtype.Sculpture,
        "Blue creatures you control" => probe.Yours && probe.Card == "Merfolk of the Pearl Trident",
        "Black creatures" => probe.Card == "Scathe Zombies",
        "White creatures and blue creatures" => probe.Card is "Merfolk of the Pearl Trident" or "Serra Angel" or "Wall of Omens" || probe.Colors is not null,
        "Creatures you control with +1/+1 counters on them" => probe.Yours && probe.Counter == CounterType.PlusOnePlusOne,
        "Creatures your opponents control with counters on them" => !probe.Yours && probe.Counter is not null,
        "Creatures your opponents control with -1/-1 counters on them" => !probe.Yours && probe.Counter == CounterType.MinusOneMinusOne,
        "Creatures that are enchanted" => probe.Aura,
        _ => throw new InvalidOperationException(subject),
    };

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture",
        TypeLine = node.Parameters.StartsWith("Equipped", StringComparison.Ordinal) ? "Artifact — Equipment" : "Enchantment — Aura",
    };

    private static bool Attached(string subject) => subject is "Enchanted creature" or "Equipped creature";

    public override void Arrange(LineReading node, Scene scene)
    {
        if (GroupAttackRequirementCase.Of(node) is { } requirement)
        {
            scene.Facts["GroupAttackCase"] = requirement;
            return;
        }
        var parts = node.Parameters.Split(';');
        scene.Facts["EquipmentExpected"] = parts[0] == "Equipped creature";
        var expected = new List<(bool Attack, bool Block, bool BeBlocked)>();
        for (var i = 0; i < Probes.Length; i++)
        {
            var probe = Probes[i];
            var match = Attached(parts[0]) ? i == 0 : Matches(parts[0], probe);
            var pairRestriction = parts[1] switch
            {
                "be blocked except by Walls" => probe.Card != "Wall of Omens",
                "be blocked except by artifact creatures and/or white creatures" => probe.Card is not ("Memnite" or "Serra Angel" or "Wall of Omens"),
                _ => false,
            };
            expected.Add((match && parts[1] == "attack or block", match && parts[1] is "attack or block" or "block",
                match && parts[1] == "be blocked" || pairRestriction));
        }
        scene.Facts["Expected"] = expected;
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var requirement = scene.Facts.GetValueOrDefault("GroupAttackCase") as GroupAttackRequirementCase;
        var subject = requirement?.Subject ?? node.Parameters.Split(';')[0];
        var definition = subject == "Equipped creature" ? CardDefinition.Artifact("Fixture", "{1}").WithSubtypes(CardSubtype.Equipment)
            : CardDefinition.Enchantment("Fixture", "{1}");
        if (subject == "Enchanted creature") definition.WithSubtypes(CardSubtype.Aura);
        if (!omitLine) definition = definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        var source = game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition, scene.You));
        if (requirement is not null) return requirement.Observe(game, source, scene);
        scene.Facts["EquipmentObserved"] = CurrentTypes.HasSubtype(source, CardSubtype.Equipment);
        var effects = game.Services.Effects;
        var observed = new List<(bool Attack, bool Block, bool BeBlocked)>();
        var attached = Attached(node.Parameters.Split(';')[0]);
        Permanent? host = null;
        foreach (var probe in Probes)
        {
            var controller = probe.Yours ? game.Alice : game.Bob;
            var creature = (Permanent)game.Place(controller, probe.Card);
            if (probe.AddedType is { } type) effects.Register(TypeEffects.AddSubtype(creature, type));
            if (probe.Aura) ((Permanent)game.Place(controller, "Rancor")).AttachTo(creature);
            if (probe.Counter is { } counter) CountersService.Add(creature, counter, 1);
            if (probe.Colors is { } colors) effects.Register(ColorEffects.BecomesColors(creature, colors));
            if (attached && host is null)
            {
                host = creature;
                source.AttachTo(host);
            }
            observed.Add((effects.HasRestriction(creature, CombatRestriction.CannotAttack),
                effects.HasRestriction(creature, CombatRestriction.CannotBlock),
                effects.HasRestriction(creature, CombatRestriction.CannotBeBlocked)
                || host is not null && effects.ForbiddenBlock(host, creature) is not null));
        }
        scene.Facts["Observed"] = observed;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (GroupAttackRequirementCase.Of(node) is not null)
        {
            GroupAttackRequirementCase.CheckScene(scene);
            return;
        }
        Assert.Equal(scene.Facts["EquipmentExpected"], scene.Facts["EquipmentObserved"]);
        Assert.Equal((List<(bool, bool, bool)>)scene.Facts["Expected"]!, (List<(bool, bool, bool)>)scene.Facts["Observed"]!);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        if (GroupAttackRequirementCase.Of(node) is not null)
        {
            foreach (var candidate in PoolReadings.Where(r => r != node && GroupAttackRequirementCase.Of(r) is not null))
                yield return candidate;
            yield break;
        }
        var plain = PoolReadings.Where(r => GroupAttackRequirementCase.Of(r) is null)
            .Select(r => r.Parameters.Split(';')).ToArray();
        foreach (var subject in plain.Select(p => p[0]).Distinct().Where(s => s != parts[0]))
            yield return node with { Parameters = $"{subject};{parts[1]}" };
        foreach (var clause in plain.Select(p => p[1]).Distinct().Where(c => c != parts[1]))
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
        Assert.Equal(17, proof.PoolReadings.Count(r => GroupAttackRequirementCase.Of(r) is null));
        foreach (var subject in new[] { "All creatures", "Creatures your opponents control", "Goblin creatures",
                     "Other Goblin creatures you control", "Juggernauts you control", "Enchanted creature" })
            Assert.Contains(proof.PoolReadings, reading => reading.Parameters == $"{subject};each combat if able");
        var cards = StaticCombatRestrictionInAGameTests.Readings.Select(r => (string)r[0]).ToArray();
        Assert.All(cards, card => Assert.Contains(card, proof.CardsIn("")));
        var played = new HashSet<LineReading>();
        foreach (var card in cards)
        {
            var entity = EmbeddedCardRepository.Shared.GetByName(card)!;
            var line = Assert.Single(PrintedLines.Of(entity), l => Family.Read(entity, l.Text) is not null);
            var reading = Family.Read(entity, line.Text)!;
            Assert.Equal(line.Text, Family.TryRender(reading));
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading), entity));
            await ProofRunner.For(proof).Baseline(reading);
            played.Add(reading);
        }
        // Include readings on cards whose other lines are still unproved.
        foreach (var reading in proof.PoolReadings.Except(played))
        {
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading)));
            await ProofRunner.For(proof).Baseline(reading);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompleteCardsPassThePlayerDeckGate(int seats)
    {
        var playable = new[] { "Bedlam", "Deepchannel Mentor", "Frenetic Raptor", "Herald of Secret Streams", "Light of Day",
            "Kulrath Knight", "Magistrate's Veto", "Razorjaw Oni", "Song of Serenity", "Spitting Dilophosaurus" };
        using var game = new Majik.TestSupport.TestGame(alice: new(Deck: playable), carol: seats == 3 ? new() : null, playersGame: true);
        Assert.All(game.Alice.Zones.Library.GetCards(), card => Assert.True(CardImplementation.IsPlayable(card, out var why), why));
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
        (name, cell) => Play(name, cell, omitLine: false), output,
        (name, cell) => Play(name, cell, omitLine: true));

    internal static Task Play(string name, Variant cell, bool omitLine) =>
        StaticCombatRestrictionInAGameTests.HasGroupAttack(name) ? GroupAttackRequirementCase.Play(name, cell, omitLine)
        : AttachedCombatRestrictionInAGameTests.IsProvedHere(name) ? AttachedCombatRestrictionInAGameTests.PlayReading(name, cell, omitLine)
        : StaticCombatRestrictionInAGameTests.Play(name, cell, omitLine);

    [Fact]
    public async Task TheTextRouteAppliesTheSameGroupAttackRequirements()
    {
        foreach (var card in Family.PlayedCards().Where(StaticCombatRestrictionInAGameTests.HasGroupAttack))
            await GroupAttackRequirementCase.Play(card, Variant.Plain, textRoute: true);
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

    [Theory]
    [InlineData("Enchanted creature can't block this turn.")]
    [InlineData("Enchanted creature can't be blocked except by Walls unless its controller pays {1}.")]
    [InlineData("Enchanted creature can't be blocked except by white creatures and artifact creatures.")]
    [InlineData("Enchanted creature can't be blocked except by Walls. Draw a card.")]
    public void ReaderRefusesPartialAttachedRestrictions(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment — Aura", OracleText = text }, text));
}
