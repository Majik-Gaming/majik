using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Rules;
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
        TypeLine = StaticDeclarationGame.Owns(node) ? StaticDeclarationGame.TypeOf(Family.TryRender(node)!)
            : node.Parameters.StartsWith("Equipped", StringComparison.Ordinal) ? "Artifact — Equipment"
            : node.Parameters.StartsWith("Enchanted", StringComparison.Ordinal) ? "Enchantment — Aura"
            : "Creature",
    };

    private static bool Attached(string subject) => subject is "Enchanted creature" or "Equipped creature" or "Enchanted permanent";
    private static bool StopsCrew(string clause) => clause.Contains("crew Vehicles", StringComparison.Ordinal);

    public override void Arrange(LineReading node, Scene scene)
    {
        if (StaticDeclarationGame.Owns(node))
        {
            scene.Facts["DeclarationText"] = Family.TryRender(node)!;
            return;
        }
        if (GroupAttackRequirementCase.Of(node) is { } requirement)
        {
            scene.Facts["GroupAttackCase"] = requirement;
            return;
        }
        if (StaticCombatPairCase.Of(node) is { } pair)
        {
            scene.Facts["PairCase"] = pair;
            return;
        }
        var parts = node.Parameters.Split(';');
        scene.Facts["EquipmentExpected"] = parts[0] == "Equipped creature";
        var crews = StopsCrew(parts[1]);
        var expected = new List<(bool, bool, bool, bool, bool, bool)>();
        for (var i = 0; i < Probes.Length; i++)
        {
            var probe = Probes[i];
            var match = Attached(parts[0]) ? i == 0 : Matches(parts[0], probe);
            expected.Add((match && (crews || parts[1] is "attack" or "attack or block"),
                match && (crews || parts[1] is "attack or block" or "block"), match && parts[1] == "be blocked",
                match && crews, match && crews, match && crews && !parts[1].EndsWith("mana abilities", StringComparison.Ordinal)));
        }
        scene.Facts["Expected"] = expected;
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        if (StaticDeclarationGame.Owns(node))
        {
            var text = (string)scene.Facts["DeclarationText"]!;
            var frame = omitLine ? null : Assert.Single(Family.Define(node)!.Value);
            return StaticDeclarationGame.Verify(game, StaticDeclarationGame.Build(game, scene.You, text, frame), text, omitLine: false);
        }
        var pair = scene.Facts.GetValueOrDefault("PairCase") as StaticCombatPairCase;
        var requirement = scene.Facts.GetValueOrDefault("GroupAttackCase") as GroupAttackRequirementCase;
        var subject = pair?.Subject ?? requirement?.Subject ?? node.Parameters.Split(';')[0];
        var definition = subject == "Equipped creature" ? CardDefinition.Artifact("Fixture", "{1}").WithSubtypes(CardSubtype.Equipment)
            : Attached(subject) ? CardDefinition.Enchantment("Fixture", "{1}").WithSubtypes(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(subject == "Enchanted permanent"
                    ? EnchantCreatureFamily.Host.Permanent : EnchantCreatureFamily.Host.Creature))
            : CardDefinition.Creature("Fixture", "{1}", 2, 2);
        if (!omitLine) definition = definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        var source = game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition, scene.You));
        if (requirement is not null) return requirement.Observe(game, source, scene);
        if (pair is not null)
        {
            pair.Check(game, source, game.Alice, game.Bob, scene);
            return Task.CompletedTask;
        }
        scene.Facts["EquipmentObserved"] = CurrentCharacteristics.HasSubtype(source, CardSubtype.Equipment);
        var effects = game.Services.Effects;
        var observed = new List<(bool, bool, bool, bool, bool, bool)>();
        using var scope = game.Game.EnterScope();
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
                effects.HasRestriction(creature, CombatRestriction.CannotBeBlocked), effects.CantCrew(creature),
                ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(new ActivatedAbility(creature, controller)),
                ActivatedAbilityRestrictions.IsManaAbilityRestricted(new ManaAbility(creature, controller, ManaCost.Parse("{G}")))));
        }
        scene.Facts["Observed"] = observed;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (StaticDeclarationGame.Owns(node)) return;
        if (GroupAttackRequirementCase.Of(node) is not null)
        {
            GroupAttackRequirementCase.CheckScene(scene);
            return;
        }
        if (StaticCombatPairCase.Of(node) is not null)
        {
            StaticCombatPairCase.CheckScene(scene);
            return;
        }
        Assert.Equal(scene.Facts["EquipmentExpected"], scene.Facts["EquipmentObserved"]);
        Assert.Equal((List<(bool, bool, bool, bool, bool, bool)>)scene.Facts["Expected"]!, (List<(bool, bool, bool, bool, bool, bool)>)scene.Facts["Observed"]!);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        if (StaticDeclarationGame.Owns(node))
        {
            (string Printed, string Other)[] pairs =
            [
                ("power is 3 or less", "power is 4 or less"),
                ("can't be blocked except by creatures with flying", "can't be blocked by creatures with flying"),
                ("if it's black", "if it's blue"),
                ("you control a Gate", "you control a land"),
                ("seven or more cards in your graveyard", "six or more cards in your graveyard"),
            ];
            foreach (var (printed, other) in pairs)
            {
                if (!node.Parameters.Contains(printed, StringComparison.Ordinal)) continue;
                var mutant = node with { Parameters = node.Parameters.Replace(printed, other, StringComparison.Ordinal) };
                if (Family.TryRender(mutant) is not null) yield return mutant;
            }
            yield break;
        }
        var parts = node.Parameters.Split(';');
        if (GroupAttackRequirementCase.Of(node) is not null)
        {
            foreach (var candidate in PoolReadings.Where(r => r != node && GroupAttackRequirementCase.Of(r) is not null))
                yield return candidate;
            yield break;
        }
        if (StaticCombatPairCase.Of(node) is { } pair)
        {
            var noMatches = "Creatures you control with -1/-1 counters on them";
            yield return node with { Parameters = $"{noMatches};{parts[1]}" };
            var altered = pair.BlockerSide ? "be blocked by "
                : pair.Except ? "be blocked by " : "be blocked except by ";
            yield return node with { Parameters = $"{parts[0]};{altered}{pair.Other}" };
            yield break;
        }

        if (StopsCrew(parts[1]))
        {
            const string exemption = CannotActivateFamily.ManaException;
            yield return node with { Parameters = parts[1].EndsWith(exemption, StringComparison.Ordinal)
                ? node.Parameters[..^exemption.Length] : node.Parameters + exemption };
            yield return node with { Parameters = "Enchanted creature;attack or block" };
            yield break;
        }

        var plain = PoolReadings.Where(r => !StaticDeclarationGame.Owns(r) && StaticCombatPairCase.Of(r) is null && GroupAttackRequirementCase.Of(r) is null)
            .Select(r => r.Parameters.Split(';')).Where(words => words[0] != "Enchanted permanent" && !StopsCrew(words[1])).ToArray();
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
        Assert.Contains(proof.PoolReadings, reading => reading.Parameters == "Juggernauts you control;be blocked by Walls");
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
            var citation = Family.Cite(reading);
            Assert.DoesNotContain(',', citation);
            Assert.Equal(reading, Family.Uncite(citation));
            await ProofRunner.For(proof).Baseline(reading);
        }
    }

    [Theory]
    [InlineData("Hobble", "Enchanted creature can't block if it's black.",
        "Enchanted creature can't block unless it's black.")]
    [InlineData("Dust Corona", "Enchanted creature gets +2/+0 and can't be blocked by creatures with flying.",
        "Enchanted creature gets +2/+0 and can't block creatures with flying.")]
    [InlineData("Tanglewalker", "Each creature you control can't be blocked as long as defending player controls an artifact land.",
        "As long as you control an artifact land, creatures you control can't be blocked.")]
    [InlineData("Copper Carapace", "Equipped creature gets +2/+2 and can't block.",
        "Equipped creature can't block.")]
    [InlineData("Moat", "Creatures without flying can't attack.",
        "Creatures you control can't attack.")]
    [InlineData("Infiltrator's Magemark", "Creatures you control that are enchanted get +1/+1 and can't be blocked except by creatures with defender.",
        "Creatures you control get +1/+1 and can't be blocked except by creatures with defender.")]
    [InlineData("Evil Eye of Orms-by-Gore", "Non-Eye creatures you control can't attack.",
        "Creatures you control can't attack.")]
    public async Task AChangeToTheReadingFailsThePrintedRulesGame(string card, string line, string changed)
    {
        var entity = EmbeddedCardRepository.Shared.GetByName(card)!;
        var printed = Assert.IsType<LineReading>(Family.Read(entity, line));
        var mutant = Assert.IsType<LineReading>(Family.Read(new CardEntity
        {
            Name = entity.Name, TypeLine = entity.TypeLine, OracleText = changed,
        }, changed));
        var frame = Assert.Single(Family.Define(mutant)!.Value);
        Assert.NotEqual(Assert.Single(Family.Define(printed)!.Value), frame);
        var proof = new StaticCombatRestrictionProof();
        await ProofRunner.For(proof).Baseline(printed);
        using var game = new TestGame();
        var source = StaticDeclarationGame.Build(game, game.Alice, line, frame);
        Assert.True(await FamilyAudit.AssertionFails(() => StaticDeclarationGame.Verify(game, source, line, omitLine: false)), changed);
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
    public async Task TheTextRouteAppliesTheSamePrintedPairs()
    {
        foreach (var card in Family.PlayedCards())
        {
            if (StaticCombatRestrictionInAGameTests.HasGroupAttack(card))
                await GroupAttackRequirementCase.Play(card, Variant.Plain, textRoute: true);
            else if (StaticCombatRestrictionInAGameTests.HasPair(card))
                await StaticCombatPairCase.Play(card, Variant.Plain, textRoute: true);
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Wording = "an opponent")]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public Task SourceLeaves() => new StaticCombatRestrictionInAGameTests().MentorStopsLateMerfolkUntilItLeavesOrLosesTheAbility(true);

    private Task Sweep(Variant variant) => new StaticCombatRestrictionProof().Sweep("", variant,
        (name, cell) => StaticCombatRestrictionInAGameTests.PlayClaimed(name, cell), output,
        (name, cell) => StaticCombatRestrictionInAGameTests.PlayClaimed(name, cell, omitLine: true));

    [Theory]
    [InlineData("Creatures can't block this turn.")]
    [InlineData("Creatures can't block unless their controller pays {1}.")]
    [InlineData("Creatures can't block more than one creature.")]
    [InlineData("Creatures block if able.")]
    [InlineData("Creatures you control attacks each combat if able.")]
    [InlineData("Enchanted creature attack each combat if able.")]
    [InlineData("Creatures you control attack each combat if able. Draw a card.")]
    [InlineData("Creatures you control attack each combat if able and can't block.")]
    [InlineData("Creatures you control have haste and attack each combat if able unless you pay {1}.")]
    [InlineData("Until your next turn, creatures you control attack each combat if able.")]
    [InlineData("Create a token with \"Creatures you control attack each combat if able.\".")]
    [InlineData("Creatures can't block. Draw a card.")]
    [InlineData("Blue creatures and can't block.")]
    [InlineData("Creatures can't be blocked by more than one Beast.")]
    [InlineData("Enchanted creature can't attack or block.")]
    [InlineData("Choose one —\n• Creatures can't block.")]
    [InlineData("As long as this creature is tapped, creatures can't block more than one creature.")]
    [InlineData("Create a token with \"Creatures can't block.\"")]
    public void ReaderRefusesNearMisses(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment", OracleText = text }, text));

    [Theory]
    [InlineData("Enchanted creature can't block this turn.")]
    [InlineData("Enchanted creature can't be blocked except by Walls unless its controller pays {1}.")]
    [InlineData("Enchanted creature can't be blocked except by white creatures and artifact creatures.")]
    [InlineData("Enchanted creature can't be blocked except by Walls. Draw a card.")]
    public void ReaderRefusesPartialAttachedRestrictions(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Enchantment — Aura", OracleText = text }, text));
}
