using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>What the activated frame of one simple instruction reads, how it cites and writes it, and what it refuses.</summary>
[Trait("Category", "Guard")]
public sealed class SimpleActivationFamilyTests
{
    private static readonly SimpleActivationFamily Family = new();

    [Theory]
    [InlineData("Land", "{T}, Sacrifice a creature: You gain 1 life.", "gain-life", "new CostDef.TapSelf(), new CostDef.Sacrifice(")]
    [InlineData("Creature — Beast", "Sacrifice a Beast: You gain 4 life.", "gain-life", "new CostDef.Sacrifice(")]
    [InlineData("Creature — Cleric", "{1}, Sacrifice another creature: Draw a card.", "draw", "new CostDef.Mana(\"{1}\"), new CostDef.Sacrifice(")]
    [InlineData("Creature — Cleric", "{1}, Pay 1 life: Draw a card.", "draw", "new CostDef.Life(1)")]
    [InlineData("Enchantment", "{2}, Sacrifice this enchantment: Draw two cards.", "draw", "CostDef.SacrificeSelf.ThisEnchantment")]
    [InlineData("Artifact Creature — Golem", "Sacrifice this creature: You gain 3 life.", "gain-life", "CostDef.SacrificeSelf.ThisCreature")]
    [InlineData("Land", "{T}, Sacrifice a creature: Draw a card. Activate only once each turn.", "draw", "TimingDef.OncePerTurn")]
    [InlineData("Creature — Cat", "{W/U}, {T}: You gain 1 life. Activate only as a sorcery.", "gain-life", "TimingDef.Sorcery")]
    [InlineData("Creature — Vampire", "Sacrifice a creature: Scry 1.", "scry", "new EffectDef.LibraryLook(LibraryOperation.Scry")]
    [InlineData("Artifact", "{1}, {T}: Scry 2.", "scry", "new EffectDef.LibraryLook(LibraryOperation.Scry")]
    [InlineData("Creature — Turtle", "{2}{U}: Surveil 1.", "surveil", "new EffectDef.LibraryLook(LibraryOperation.Surveil")]
    [InlineData("Creature — Cleric", "{T}: Mill two cards.", "mill", "new EffectDef.Mill(new Drawers.You()")]
    [InlineData("Creature — Cleric", "{T}: Mill six cards.", "mill", "new EffectDef.Mill(new Drawers.You()")]
    [InlineData("Artifact", "{3}: Each player mills two cards.", "each-player-mills", "new EffectDef.Mill(new Drawers.Each(DamagedPlayers.Each)")]
    [InlineData("Artifact", "{T}: Each opponent mills two cards.", "players-mill", "new EffectDef.Mill(new Drawers.Each(DamagedPlayers.Opponents)")]
    [InlineData("Creature — Spirit", "{0}: Return this creature to its owner's hand.", "return-self", "new EffectDef.ReturnSelfToOwnersHand(\"this creature\")")]
    [InlineData("Artifact", "{1}, {T}: Destroy all artifacts, creatures, and enchantments.", "destroy-group", "new EffectDef.Destroy(new Affected.Each(")]
    [InlineData("Enchantment", "{1}{G}{G}: Destroy all other enchantments.", "destroy-group", "ObjectFilter.Other")]
    [InlineData("Creature — Cleric", "{2}{W}, {T}, Sacrifice this creature: Destroy all enchantments.", "destroy-group", "new EffectDef.Destroy(")]
    [InlineData("Creature — Bird", "{3}{W}{W}, Sacrifice this creature: Exile all black creatures.", "exile-group", "new EffectDef.Exile(new Affected.Each(")]
    [InlineData("Artifact", "{T}: Destroy all artifacts. They can't be regenerated.", "destroy-group", "CantBeRegenerated = true")]
    [InlineData("Artifact", "{T}: Destroy each nonland permanent with mana value 1 or less.", "destroy-group", "new EffectDef.Destroy(")]
    [InlineData("Artifact", "{X}, {T}: Destroy all creatures with mana value X or less.", "destroy-group", "new ManaValueBound(")]
    [InlineData("Artifact", "{T}: Destroy all creatures with mana value equal to the number of charge counters on this artifact.", "destroy-group", "new ManaValueBound(")]
    public void TheFrameOfOneInstructionRoundTrips(string type, string line, string partition, string source)
    {
        var row = Row(type, line);
        var printed = PrintedLines.Of(row).Single(occurrence => occurrence.Number > 0);
        var reading = Family.Read(row, printed).Should().BeOfType<LineReading>().Which;

        reading.Parameters.Should().Be($"{partition};{line}");
        Family.PartitionOf(reading).Should().Be(partition);
        Family.TryRender(reading).Should().Be(line);
        Family.Cite(reading).Should().NotContain(",", "records separate citations with commas");
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.Uncite(Family.Cite(reading)).Should().Be(reading);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Targets.Should().BeEmpty();
        var generated = DefinitionGenerator.Generate(row).Card.Should().BeOfType<GeneratedCard>().Which;
        generated.Definition.Faces[0].Abilities.Should().Equal(frame);
        DefinitionSource.Write(generated).Should().Contain(source);
    }

    // CR 109.5: "you" on the ability refers to the player who activated it.
    [Fact]
    public async Task AnyPlayerMayActivateAndTheActivatorDraws()
    {
        const string line = "{T}, Sacrifice a creature: Draw a card. Any player may activate this ability.";
        var row = Row("Land", line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;
        Family.TryRender(reading).Should().Be(line);
        var generated = DefinitionGenerator.Generate(row).Card.Should().BeOfType<GeneratedCard>().Which;
        var frame = generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Timing.AnyPlayerMayActivate.Should().BeTrue();

        using var game = new TestGame();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(generated.Definition, game.Alice));
        var ability = source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var drawn = game.Place(game.Bob, "Forest", ZoneType.Library);
        game.Script(game.Bob).QueueChoice(_ => [creature]);

        (await game.ActivateAsync(game.Bob, ability)).Should().BeTrue();
        await game.ResolveAsync();

        source.IsTapped.Should().BeTrue();
        creature.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(drawn);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData("{T}: Target player mills two cards.")]
    [InlineData("{T}: Target opponent mills two cards.")]
    public void APlayerTargetMills(string line)
    {
        var row = Row("Artifact", line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;
        Family.PartitionOf(reading).Should().Be("players-mill");
        Family.TryRender(reading).Should().Be(line);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Targets.Should().ContainSingle();
        frame.Effect.Should().Be(new EffectDef.Mill(new Drawers.Target(0), QuantityDef.Of(2)));
    }

    [Theory]
    [InlineData("Creature — Wizard", "{U}{U}{U}, {T}: Return target permanent to its owner's hand.")]
    [InlineData("Enchantment", "Sacrifice this enchantment: Return target creature to its owner's hand.")]
    [InlineData("Creature — Wizard", "{2}{U}, {T}: Return another target creature to its owner's hand.")]
    public void TheReturnOfATargetRoundTrips(string type, string line)
    {
        var row = Row(type, line);
        var reading = Family.Read(row, PrintedLines.Of(row).Single(occurrence => occurrence.Number > 0))
            .Should().BeOfType<LineReading>().Which;

        Family.PartitionOf(reading).Should().Be("return-target");
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Targets.Should().ContainSingle();
        frame.Effect.Should().BeOfType<EffectDef.ReturnToOwnersHand>();
    }

    [Theory]
    [InlineData("{T}: Return target creature card from your graveyard to your hand.")]
    [InlineData("{2}, {T}, Sacrifice this land: Return target artifact card from your graveyard to your hand.")]
    [InlineData("{1}{U}, {T}: Put target artifact card from your graveyard on top of your library.")]
    [InlineData("{2}: Put target card from your graveyard on the bottom of your library.")]
    public void AGraveyardTargetRoundTrips(string line)
    {
        var row = Row("Land", line);
        var printed = PrintedLines.Of(row).Single(occurrence => occurrence.Number > 0);
        var reading = Family.Read(row, printed).Should().BeOfType<LineReading>().Which;
        Family.PartitionOf(reading).Should().Be("graveyard-return");
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Targets.Should().ContainSingle();
        frame.Effect.Should().BeOfType<EffectDef.ReturnFromGraveyard>();
    }

    [Theory]
    [InlineData("{T}: Return target creature to your hand.")]
    [InlineData("{T}: Return target creature card from a graveyard to your hand.")]
    [InlineData("{T}: Return two target creature cards to their owners' hands.")]
    [InlineData("{T}: Return target creature to its owner's hand. Draw a card.")]
    [InlineData("{T}: Return it to its owner's hand.")]
    [InlineData("{T}: Return all creatures to their owners' hands.")]
    public void AReturnOneWordAway_IsNotRead(string text)
    {
        var row = Row("Creature — Cleric", text);
        foreach (var occurrence in PrintedLines.Of(row))
            Family.Read(row, occurrence).Should().BeNull();
    }

    [Fact]
    public void ACardSacrificedUnderItsOwnNameIsReadBackByThatName()
    {
        const string line = "{2}, Sacrifice Fixture Orb: You gain 2 life.";
        var row = Row("Artifact", line, "Fixture Orb");
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;

        reading.Self.Should().Be("Fixture Orb");
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        DefinitionSource.Write(DefinitionGenerator.Generate(row).Card!).Should().Contain("new CostDef.SacrificeSelf(CardName)");
    }

    [Theory]
    // Costs with no row and costs no row will hold.
    [InlineData("{X}, Sacrifice a creature: Draw a card.")]
    [InlineData("Sacrifice X creatures: Draw a card.")]
    [InlineData("{1}, Pay 1 life: Draw a card, then discard a card.")]
    [InlineData("{T}, Sacrifice a creature: Draw six cards.")]
    [InlineData("Discard a land card: Draw a card.")]
    [InlineData("Discard your hand: Draw a card.")]
    [InlineData("Remove a +1/+1 counter from a creature you control: Draw a card.")]
    [InlineData("{2}, Exile this artifact: Draw a card.")]
    [InlineData("{T}, Pay {E}{E}: Draw a card.")]
    // Instructions with no row, targets, counted numbers and two instructions.
    [InlineData("{T}, Sacrifice a creature: Target player draws a card.")]
    [InlineData("{T}, Sacrifice a creature: Each player may draw a card.")]
    [InlineData("{T}, Sacrifice a creature: You may draw a card.")]
    [InlineData("{T}, Sacrifice a creature: Draw a card for each creature you control.")]
    [InlineData("{T}, Sacrifice an artifact: You gain life equal to its toughness.")]
    [InlineData("{T}, Sacrifice an artifact: You gain life equal to the sacrificed creature's toughness.")]
    [InlineData("{T}, Sacrifice a creature: You gain that much life.")]
    [InlineData("{T}, Sacrifice a creature: Draw a card. You lose 1 life.")]
    [InlineData("{T}, Sacrifice a creature: Draw a card. You gain 1 life.")]
    [InlineData("{T}, Sacrifice a creature: Scry 1, then draw a card.")]
    [InlineData("{T}, Sacrifice a creature: Scry X.")]
    [InlineData("{T}, Sacrifice a creature: Scry 21.")]
    [InlineData("{T}: Surveil X.")]
    [InlineData("{T}: Scry 1. Draw a card.")]
    [InlineData("{T}: You may mill a card.")]
    // A group with no words here: a counted bound, another spelling of "you don't control", a qualifier with no reader,
    // a duration, a choice and the sentence about regeneration after "each".
    // An X only the cost, or only the instruction, names (CR 107.3a).
    [InlineData("{T}: Destroy all creatures with mana value X or less.")]
    [InlineData("{X}, {T}: Destroy all creatures with mana value 2 or less.")]
    [InlineData("{T}: Destroy all creatures with mana value equal to the number of cards in your hand.")]
    [InlineData("{T}: Destroy all creatures your opponents control.")]
    [InlineData("{T}: Destroy all Auras attached to target creature.")]
    [InlineData("{T}: Destroy all permanents of the color of your choice.")]
    [InlineData("{T}: Destroy all creatures except for Dragons.")]
    [InlineData("{T}: Exile all creatures until this artifact leaves the battlefield.")]
    [InlineData("{T}: Destroy each creature. It can't be regenerated.")]
    [InlineData("{T}: Destroy all creatures. It can't be regenerated.")]
    [InlineData("{T}: Destroy all creatures. Draw a card.")]
    [InlineData("{T}: Destroy all creatures and you gain 1 life.")]
    [InlineData("{T}: Destroy target creature.")]
    [InlineData("{T}: Mill X cards.")]
    [InlineData("{T}: Target player mills two cards, then you gain 1 life.")]
    [InlineData("{T}: Mill a card, then you gain 1 life.")]
    [InlineData("{T}: Return target artifact card from your graveyard to your hand tapped.")]
    [InlineData("{T}: Put target card from your graveyard on top of your library instead.")]
    [InlineData("{T}: Look at the top card of your library, then draw a card.")]
    [InlineData("{T}, Sacrifice a creature: You gain 1 life and draw a card.")]
    // Restrictions this frame leaves to others, and words before a dash (CR 207.2c, 207.2d).
    [InlineData("{T}, Sacrifice a creature: Draw a card. Activate only if you own a card in exile.")]
    [InlineData("{T}, Sacrifice a creature: Draw a card. This ability costs {1} less to activate.")]
    [InlineData("{T}, Sacrifice a creature: Draw a card. Only an opponent may activate this ability.")]
    [InlineData("Boast — {1}: Draw a card.")]
    [InlineData("Max speed — {T}: Draw a card.")]
    [InlineData("Channel — {1}, Discard this card: Draw a card.")]
    // Granted to another object, or read from another face or section.
    [InlineData("Creatures you control have \"{T}: Draw a card.\"")]
    [InlineData("Station\n8+ | Flying\n{2}, Sacrifice a creature: Draw a card.")]
    // It names what the cost used, and another card's name is no source.
    [InlineData("{T}, Sacrifice Another Fixture: Draw a card.")]
    public void NeighboringLinesAreNotRead(string text)
    {
        var row = Row("Creature — Cleric", text);
        foreach (var occurrence in PrintedLines.Of(row))
            Family.Read(row, occurrence).Should().BeNull();
    }

    [Theory]
    [InlineData("Instant")]
    [InlineData("Sorcery")]
    public void AnInstantOrSorceryHasNoSuchAbility(string type) =>
        Family.Read(Row(type, "{1}: Draw a card."), "{1}: Draw a card.").Should().BeNull();

    /// <summary>A line an earlier draw family prints stays that family's.</summary>
    [Theory]
    [InlineData("Artifact", "{1}, {T}, Sacrifice this artifact: Draw a card.")]
    [InlineData("Land", "{1}, {T}, Sacrifice this land: Draw a card.")]
    [InlineData("Land", "{2}, {T}, Sacrifice this land: Return target Dragon creature card or Ugin planeswalker card from your graveyard to your hand.")]
    [InlineData("Land", "{1}{U}, {T}: Surveil 1.")]
    public void AnEarlierDrawFamilyKeepsItsLines(string type, string line)
    {
        var row = Row(type, line);
        Family.Read(row, line).Should().BeNull();
        DefinitionGenerator.Readers.Where(reader => reader.Read(row, line) is not null).Should().ContainSingle();
    }

    /// <summary>No two whole-line families read one printed line of the pool that this one reads.</summary>
    [Fact]
    public void NoOtherFamilyReadsALineThisOneReads()
    {
        var others = DefinitionGenerator.Readers.Where(reader => reader.Name != SimpleActivationFamily.FamilyName).ToArray();
        var claimed = (from card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
                       from line in PrintedLines.Of(card)
                       where line.Number > 0 && Family.Read(card, line) is not null
                       select (card, line)).ToArray();

        claimed.Should().NotBeEmpty();
        var twice = from hit in claimed
                    from other in others
                    where other.Read(hit.card, hit.line) is not null
                    select $"{hit.card.Name}: {other.Name}: {hit.line.RecordText}";
        twice.Should().BeEmpty();
    }

    private static CardEntity Row(string type, string text, string name = "Frame Fixture") => new()
    {
        Name = name,
        Layout = "normal",
        TypeLine = type,
        ManaCost = type == "Land" ? null : "{2}",
        Power = type.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
        Toughness = type.Contains("Creature", StringComparison.Ordinal) ? "2" : null,
        OracleText = text,
    };
}
