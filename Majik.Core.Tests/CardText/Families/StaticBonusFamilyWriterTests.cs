using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The reader, the definition and the writer of "Equipped/Enchanted creature gets +N/+M and has keywords" (#5940).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class StaticBonusFamilyWriterTests
{
    private static readonly StaticBonusFamily Family = new();
    private readonly IAbilitySourceWriter _writer = Family;

    private const string EquipmentType = "Artifact — Equipment";
    private const string AuraType = "Enchantment — Aura";

    private static LineReading? Read(string line, string typeLine = EquipmentType) =>
        Family.Read(Row("Fixture Blade", typeLine, text: line, cost: "{2}", power: null, toughness: null), line);

    // ── The reader ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("During your turn, this Spacecraft and creatures you control have hexproof.", "Artifact — Spacecraft")]
    [InlineData("During your turn, creatures you control have hexproof.", "Creature — Turtle")]
    [InlineData("During your turn, Spacecraft you control have hexproof.", "Creature — Aenar")]
    [InlineData("During your turn, Mounts and Vehicles you control have hexproof.", "Creature — Elf")]
    [InlineData("During your turn, this creature has hexproof.", "Creature — Human")]
    [InlineData("During your turn, Fixture Blade has hexproof.", "Artifact")]
    public void WritesTurnHexproofWithItsExactSubject(string line, string type)
    {
        var card = Row("Fixture Blade", type, text: line, cost: "{2}", power: null, toughness: null);
        var reading = Family.Read(card, line);
        reading.Should().NotBeNull();
        Family.TryRender(reading!).Should().Be(line);
        Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        _writer.TryWriteAbility(Family.Define(reading!)!.Value.Single(), card.Name)!.Value.Call.Should()
            .Contain("ObjectFilter.DuringYourTurn").And.Contain("AbilityChange.AddKeywords(\"Hexproof\")");
    }

    [Theory]
    [InlineData("During your turn, you and this creature have hexproof.")]
    [InlineData("During your turn, equipped creature has hexproof.")]
    [InlineData("During your turn, enchanted creature has hexproof.")]
    [InlineData("During your turn, creatures you control have hexproof from blue.")]
    [InlineData("During your turn, as long as you control a land, this creature has hexproof.")]
    public void LeavesOtherFormsOfTurnHexproofUnread(string line) =>
        Read(line, "Creature — Human").Should().BeNull();

    [Theory]
    [InlineData("Equipped creature gets +1/+1 and has trample.", "equipped +1/+1 trample")]
    [InlineData("Equipped creature has deathtouch and lifelink.", "equipped deathtouch|lifelink")]
    [InlineData("Equipped creature gets +2/+2 and has vigilance, trample, and lifelink.", "equipped +2/+2 vigilance|trample|lifelink")]
    [InlineData("Equipped creature gets −1/+1 and has reach.", "equipped -1/+1 reach")]
    [InlineData("Equipped creature gets +0/+2 and has defender.", "equipped +0/+2 defender")]
    [InlineData("Equipped creature has ward {2}.", "equipped ward {2}")]
    [InlineData("Equipped creature has protection from red.", "equipped protection from red")]
    [InlineData("Equipped creature has protection from each color.", "equipped protection from each color")]
    [InlineData("Equipped creature has melee.", "equipped melee")]
    [InlineData("Equipped creature gets +1/+1 and has vigilance and ward {1}.", "equipped +1/+1 vigilance|ward {1}")]
    [InlineData("Equipped creature gets +1/+0 and can't be blocked.", "equipped +1/+0; can't be blocked")]
    public void ReadsAnEquipmentLine(string line, string parameters) =>
        Read(line)?.Parameters.Should().Be(parameters);

    [Theory]
    [InlineData("Enchanted creature gets -2/-2.", "enchanted -2/-2")]
    [InlineData("Enchanted creature gets +2/+2 and has trample.", "enchanted +2/+2 trample")]
    [InlineData("Enchanted creature has flying.", "enchanted flying")]
    [InlineData("Enchanted creature gets +1/+0 and has first strike and haste.", "enchanted +1/+0 first strike|haste")]
    public void ReadsAnAuraLine(string line, string parameters) =>
        Read(line, AuraType)?.Parameters.Should().Be(parameters);

    [Fact]
    public void LeavesTheLineOfPowerAndToughnessAloneThatTheEquippedFamilyReads() =>
        Read("Equipped creature gets +2/+0.").Should().BeNull("the equipped family reads exactly this line");

    [Theory]
    [InlineData("Equipped creature has ward—Pay 2 life.")]                           // a ward with no generic price
    [InlineData("Equipped creature has battle cry.")]                                 // another triggered keyword
    [InlineData("Equipped creature has protection from each color except green.")]   // an unsupported exception
    [InlineData("Equipped creature gets +1/+1 and can't block.")]                    // no Equipment frame for it
    [InlineData("Equipped creature gets +1/+1 as long as you control a Goblin, then untaps.")]
    [InlineData("Equipped creature gets +1/+1 and has \"{T}: Add {G}.\"")]          // a quoted ability
    [InlineData("Equipped creature gets +1/+1 for each artifact you control.")]
    [InlineData("Equipped creature gets +1/+1 and has flying and trample, and haste.")] // not the printed list form
    [InlineData("Equipped creature gets +1/+1 and has flying, trample and haste.")]   // no serial comma
    [InlineData("Equipped creature gets +1/+1 and has flying and flying.")]            // a keyword twice
    [InlineData("Equipped creature gets +1/+1 and is a Goblin in addition to its other types.")]
    [InlineData("Equipped land has hexproof.")]                                        // another subject
    [InlineData("Equipped permanent gets +1/+1 and has trample.")]
    [InlineData("Enchanted land has hexproof.")]
    [InlineData("Equipped creature gets +1/+1 and has trample. It untaps.")]
    public void RefusesWhatItDoesNotPrintExactly(string line) => Read(line).Should().BeNull();

    [Fact]
    public void TheSubjectNamesTheKindOfCard()
    {
        Read("Equipped creature has flying.", AuraType).Should().BeNull("an Aura enchants");
        Read("Enchanted creature has flying.", EquipmentType).Should().BeNull("an Equipment equips");
        Read("Equipped creature has flying.", "Artifact").Should().BeNull();
        Read("Enchanted creature has flying.", "Creature — Aura Bird").Should().BeNull();
    }

    [Theory]
    [InlineData("Creatures you control have haste.", "creatures-you-control haste", "ObjectFilter.YouControl")]
    [InlineData("Attacking creatures you control have double strike.", "attacking-creatures-you-control double strike", "ObjectFilter.Attacking")]
    [InlineData("Other creatures you control have haste.", "other-creatures-you-control haste", "ObjectFilter.Other")]
    [InlineData("Other creatures you control have trample.", "other-creatures-you-control trample", "ObjectFilter.Other")]
    [InlineData("Creatures you control have ward {2}.", "creatures-you-control ward {2}", "ObjectFilter.YouControl")]
    [InlineData("Creatures you control have protection from red.", "creatures-you-control protection from red", "ObjectFilter.YouControl")]
    [InlineData("Creatures you control have melee.", "creatures-you-control melee", "ObjectFilter.YouControl")]
    [InlineData("Other creatures you control have ward {2}.", "other-creatures-you-control ward {2}", "ObjectFilter.Other")]
    public void RoundTripsAGroupGrant(string line, string parameters, string filter)
    {
        var reading = Read(line, "Enchantment")!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Anthem")!.Value.Call.Should().Contain(filter);
    }

    [Theory]
    [InlineData("Creatures you control have haste.")]
    [InlineData("Attacking creatures you control have double strike.")]
    [InlineData("Other creatures you control have trample.")]
    public void AGroupGrantMustBeItsOwnUnconditionalParagraph(string line)
    {
        var station = Row("Fixture Station", "Artifact — Spacecraft", text: $"Station\n2+ | Flying\n{line}",
            cost: "{2}", power: null, toughness: null);
        var modal = Row("Fixture Choice", "Enchantment", text: $"Choose one —\n• {line}\n• Draw a card.",
            cost: "{2}", power: null, toughness: null);

        Read(line, "Enchantment").Should().NotBeNull();
        Family.Read(station, line).Should().BeNull();
        Family.Read(modal, line).Should().BeNull();
    }

    [Theory]
    [InlineData("Creatures you control have ward {W}.")]
    [InlineData("Creatures you control have protection from the chosen color.")]
    [InlineData("Creatures you control have melee until end of turn.")]
    [InlineData("Creatures you control have haste until your next turn.")]
    [InlineData("Other creatures you control have ward—Pay 2 life.")]
    public void LeavesOtherGroupChangesToTheirOwnShape(string line) => Read(line, "Enchantment").Should().BeNull();

    [Theory]
    [InlineData("Dragon creatures you control get +3/+3.", "group-pt Dragon +3/+3", "Dragon", 3, 3)]
    [InlineData("Sliver creatures you control get +0/+1.", "group-pt Sliver +0/+1", "Sliver", 0, 1)]
    [InlineData("Soldier creatures you control get +1/+2.", "group-pt Soldier +1/+2", "Soldier", 1, 2)]
    public void RoundTripsAControlledSubtypeBonus(string line, string parameters, string subtype, int power, int toughness)
    {
        var reading = Read(line, "Enchantment")!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
        var call = _writer.TryWriteAbility(Family.Define(reading)!.Value.Single(), "Fixture Anthem")!.Value.Call;
        call.Should().Contain($"ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.{subtype})")
            .And.Contain("& ObjectFilter.YouControl")
            .And.Contain($"PtFormula.Of({power}, {toughness})");
    }

    [Theory]
    [InlineData("Creatures you control get +1/+1.", "creatures-you-control +1/+1", 1, 1)]
    [InlineData("Creatures you control get +0/+1.", "creatures-you-control +0/+1", 0, 1)]
    [InlineData("Creatures you control get +3/+0.", "creatures-you-control +3/+0", 3, 0)]
    public void RoundTripsABonusForEveryCreatureYouControl(string line, string parameters, int power, int toughness)
    {
        var reading = Read(line, "Enchantment")!;
        reading.Parameters.Should().Be(parameters);
        StaticBonusFamily.PartitionOf(reading).Should().Be(StaticBonusFamily.GroupPtControlled);
        Family.TryRender(reading).Should().Be(line);
        var ability = Family.Define(reading)!.Value.Single().Should().BeOfType<AbilityDef.Static>().Which;
        ability.Effect.Affects.Should().Be(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
        _writer.TryWriteAbility(ability, "Fixture Anthem")!.Value.Call.Should()
            .Contain("ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl")
            .And.Contain($"PtFormula.Of({power}, {toughness})");
    }

    [Theory]
    [InlineData("Creatures you control have haste and flying.", "of creatures_you_control haste|flying")]
    [InlineData("Attacking Goblins you control have double strike.", "of attacking_Goblins_you_control double strike")]
    [InlineData("Creatures your opponents control have haste.", "of creatures_your_opponents_control haste")]
    [InlineData("Creatures you control get -1/-1.", "of creatures_you_control -1/-1")]
    [InlineData("Creatures you control get +1/+1 and have flying.", "of creatures_you_control +1/+1 flying")]
    [InlineData("Creatures you control get +1/+1 and have ward {2}.", "of creatures_you_control +1/+1 ward {2}")]
    [InlineData("Other creatures you control get +1/+1.", "of other_creatures_you_control +1/+1")]
    [InlineData("Other Elves and Dinosaurs you control get +1/+1.", "of other_Elves_and_Dinosaurs_you_control +1/+1")]
    [InlineData("Other red Dinosaurs you control get +1/+1.", "of other_red_Dinosaurs_you_control +1/+1")]
    [InlineData("White creatures get -1/-1.", "of white_creatures -1/-1")]
    [InlineData("Creatures you control get +1/+1 as long as it's your turn.", "group-clause Creatures you control get +1/+1 as long as it's your turn.")]
    [InlineData("Creatures you control have haste as long as it's your turn.", "group-clause Creatures you control have haste as long as it's your turn.")]
    [InlineData("During your turn, tapped creatures you control have hexproof.", "group-clause During your turn%2C tapped creatures you control have hexproof.")]
    [InlineData("Equipped creatures you control get +1/+1.", "group-clause Equipped creatures you control get +1/+1.")]
    public void RoundTripsABonusForAnyGroup(string line, string parameters)
    {
        var reading = Read(line, "Enchantment")!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Anthem").Should().NotBeNull();
    }

    [Theory]
    [InlineData("Creatures you control with flying have indestructible.")]   // a keyword for a group held to a keyword
    [InlineData("Creatures you control with power 4 or greater get +1/+1.")] // a group held to power
    [InlineData("Creatures you control get +1/+1 and have flying until end of turn.")]
    [InlineData("Creatures you control get +2147483648/+3 and have flying.")]
    [InlineData("Creatures you control get +1/+1 and have ward {2} until end of turn.")]
    public void RefusesAGroupOrAGrantItDoesNotRead(string line) => Read(line, "Enchantment").Should().BeNull();

    [Theory]
    [InlineData("Creatures you control get +1/+1 for each card in your hand.")]
    [InlineData("Creatures you control get +1/+1 until end of turn.")]
    public void LeavesOtherWholeTeamBonuses(string line) => Read(line, "Enchantment").Should().BeNull();

    private const string DragonBonus = "Dragon creatures you control get +3/+3.";
    private const string OtherDinosaurs = "Other Dinosaurs you control get +1/+1.";

    [Theory]
    [InlineData(OtherDinosaurs, CardSubtype.Dinosaur, 1, 1)]
    [InlineData("Other Vampires you control get +2/+0.", CardSubtype.Vampire, 2, 0)]
    public void WritesTheExactOtherSubtypeSelector(string line, CardSubtype subtype, int power, int toughness)
    {
        var row = Row("Fixture Lord", $"Creature — {subtype}", text: line, cost: "{2}", power: "3", toughness: "3");
        var reading = Family.Read(row, line)!;
        reading.Parameters.Should().Be($"group-pt-other {subtype} +{power}/+{toughness}");
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var ability = Family.Define(reading)!.Value.Single().Should().BeOfType<AbilityDef.Static>().Which;
        ability.Effect.Affects.Should().Be(Selector.Permanents(ObjectFilter.Is(subtype) & ObjectFilter.YouControl & ObjectFilter.Other));
        _writer.TryWriteAbility(ability, row.Name)!.Value.Call.Should()
            .Contain($"ObjectFilter.Is(CardSubtype.{subtype}) & ObjectFilter.YouControl")
            .And.Contain("& ObjectFilter.Other")
            .And.Contain($"PtFormula.Of({power}, {toughness})");
    }

    [Theory]
    [InlineData("Equipped creature has “Flying.\n" + OtherDinosaurs + "\nTrample.”")]
    [InlineData("Station\n8+ | " + OtherDinosaurs)]
    [InlineData("Choose one —\n• " + OtherDinosaurs + "\n• Draw a card.")]
    public void AnOtherSubtypeBonusAlsoRequiresItsOwnOrdinaryParagraph(string oracle)
    {
        var row = Row("Fixture Lord", "Creature — Dinosaur", text: oracle, cost: "{2}", power: "3", toughness: "3");
        Family.Read(row, OtherDinosaurs).Should().BeNull();
        foreach (var printed in PrintedLines.Of(row).Skip(1))
            Family.Read(row, printed).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n12+ | Flying\n" + DragonBonus, "Artifact — Spacecraft")]
    [InlineData("Station\nSTATION 12\nFlying\n" + DragonBonus, "Artifact — Spacecraft")]
    [InlineData("Choose one —\n• " + DragonBonus + "\n• Draw a card.", "Enchantment")]
    [InlineData("Solved — " + DragonBonus, "Enchantment — Case")]
    [InlineData("{1}{U}: Level 2\n" + DragonBonus, "Enchantment — Class")]
    [InlineData("Target creature gains \"Flying.\n" + DragonBonus + "\nTrample.\"", "Enchantment")]
    [InlineData("Target creature gains “Flying.\n" + DragonBonus + "\nTrample.”", "Enchantment")]
    [InlineData("Draw a card.", "Enchantment")]
    [InlineData(DragonBonus, "Instant")]
    [InlineData(DragonBonus, "Sorcery")]
    public void AControlledSubtypeBonusMustBeItsOwnOrdinaryPermanentParagraph(string oracle, string typeLine)
    {
        var card = Row("Fixture Anthem", typeLine, text: oracle, cost: "{2}", power: null, toughness: null);
        Family.Read(card, DragonBonus).Should().BeNull();
    }

    [Fact]
    public void AClosedQuotationCanPrecedeAnOrdinarySubtypeBonus()
    {
        var card = Row("Fixture Anthem", "Enchantment", text: "Target creature gains “Flying.\nTrample.”\n" + DragonBonus,
            cost: "{2}", power: null, toughness: null);
        Family.Read(card, DragonBonus).Should().NotBeNull();
    }

    [Theory]
    [InlineData("\"", "\"")]
    [InlineData("“", "”")]
    public void AQuotedCopyWithTrailingInstructionsLeavesTheSameTextAmbiguous(string open, string close)
    {
        var quoted = $"{{T}}: This creature gains {open}Flying.\n{DragonBonus}{close} Activate only as a sorcery.";
        foreach (var oracle in new[] { $"{DragonBonus}\n{quoted}", $"{quoted}\n{DragonBonus}" })
        {
            var card = Row("Fixture Anthem", "Enchantment", text: oracle, cost: "{2}", power: null, toughness: null);
            Family.Read(card, DragonBonus).Should().BeNull();
        }
    }

    [Theory]
    [InlineData("“", "”", "“", "”")]
    [InlineData("\"", "\"", "“", "”")]
    [InlineData("“", "”", "\"", "\"")]
    [InlineData("\"", "\"", "\"", "\"")]
    public void NestedQuotedSubtypeBonusesRequireAnExactOwnedOccurrence(string outerOpen, string outerClose,
        string innerOpen, string innerClose)
    {
        var ordinary = Row("Fixture Anthem", "Enchantment", text: DragonBonus, cost: "{2}", power: null, toughness: null);
        var reading = Family.Read(ordinary, DragonBonus)!;
        reading.Should().NotBeNull();

        foreach (var trailingInstruction in new[] { "", " Activate only as a sorcery." })
        {
            var grant = $"Equipped creature has {outerOpen}{{T}}: Create a 1/1 red Dragon creature token with {innerOpen}Flying\n" +
                DragonBonus + innerClose + trailingInstruction + outerClose;
            foreach (var oracle in new[] { grant, DragonBonus + "\n" + grant, grant + "\n" + DragonBonus })
            {
                var card = Row("Fixture Anthem", "Enchantment", text: oracle, cost: "{2}", power: null, toughness: null);
                var lines = PrintedLines.Of(card);
                var quoted = lines.Single(line => line.Text.StartsWith(DragonBonus + innerClose, StringComparison.Ordinal));

                Family.Read(card, DragonBonus).Should().BeNull();
                Grammar.Engine.ReadLine<LineReading>(DragonBonus, card, out _).Should().BeNull();
                Family.Read(card, quoted).Should().BeNull();
                Grammar.Engine.ReadLine<LineReading>(quoted, card, out _).Should().BeNull();

                if (oracle == grant)
                    continue;
                var owned = lines.Single(line => line.Text == DragonBonus);
                Family.Read(card, owned).Should().Be(reading);
                Grammar.Engine.ReadLine<LineReading>(owned, card, out _).Should().Be(reading);
            }
        }
    }

    [Theory]
    [InlineData("To solve — You control a Dragon.\nSolved — " + DragonBonus, "Enchantment — Case")]
    [InlineData("Choose one —\n• " + DragonBonus + "\n• Draw a card.", "Enchantment")]
    [InlineData("Station\n8+ | " + DragonBonus, "Artifact — Spacecraft")]
    public void ScopedDuplicatesLeaveTextOnlySubtypeBonusReadingsAmbiguous(string scoped, string typeLine)
    {
        foreach (var oracle in new[] { $"{DragonBonus}\n{scoped}", $"{scoped}\n{DragonBonus}" })
        {
            var card = Row("Fixture Anthem", typeLine, text: oracle, cost: "{2}", power: null, toughness: null);
            Family.Read(card, DragonBonus).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(DragonBonus, card, out _).Should().BeNull();
        }
    }

    [Fact]
    public void RepeatedOrdinarySubtypeBonusesRemainReadable()
    {
        var card = Row("Fixture Anthem", "Enchantment", text: $"{DragonBonus}\n{DragonBonus}",
            cost: "{2}", power: null, toughness: null);
        var reading = Family.Read(card, DragonBonus);
        reading.Should().NotBeNull();
        Grammar.Engine.ReadLine<LineReading>(DragonBonus, card, out _).Should().Be(reading);
    }

    [Theory]
    [InlineData("Dragon creatures opponents control get +3/+3.")]
    [InlineData("Spaceship creatures you control get +3/+3.")]
    [InlineData("Dragon creatures you control get +3/+3 until end of turn.")]
    [InlineData("Dragon creatures you control get +3/+3 if you control a Forest.")]
    [InlineData("Dragon creatures you control get +03/+3.")]
    [InlineData("Dragon creatures you control get +2147483648/+3.")]
    public void LeavesOtherSubtypeBonusesToTheirOwnShapes(string line) => Read(line, "Enchantment").Should().BeNull();

    [Fact]
    public void ControlledSubtypeBonusWriterRequiresTheExactSelectorPartAndDuration()
    {
        var dragons = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.Dragon);
        var controlled = Selector.Permanents(dragons & ObjectFilter.YouControl);
        AbilitySourceCall? Write(ContinuousEffectDef effect) => _writer.TryWriteAbility(new AbilityDef.Static(effect), "Fixture Anthem");

        Write(ContinuousEffectDef.Of(controlled, Change(3, 3))).Should().NotBeNull();
        Write(ContinuousEffectDef.Of(controlled, Change(3, 3), Keywords("Ward"))).Should().BeNull();
        Write(ContinuousEffectDef.Of(controlled, Keywords("Flying"), Change(3, 3))).Should().BeNull("the change is printed first");
        Write(new ContinuousEffectDef(controlled, [Change(3, 3)], DurationDef.UntilEndOfTurn)).Should().BeNull();
    }

    [Theory]
    [InlineData("Equipped creature gets +1/+1 and has trample.")]
    [InlineData("Equipped creature gets −2/−1 and has reach.")]
    [InlineData("Equipped creature has deathtouch and lifelink.")]
    [InlineData("Equipped creature gets +2/+2 and has vigilance, trample, and lifelink.")]
    public void TheDefinitionPrintsBackAsTheLine(string line)
    {
        var reading = Read(line)!;
        Family.TryRender(reading).Should().Be(line.Replace('−', '-'));
        Family.Uncite(Family.Cite(reading), Row("Fixture Blade", EquipmentType, text: line)).Should().Be(reading);
    }

    [Fact]
    public void AControlledGoblinCanGiveTheBearerItsPrintedBonus()
    {
        const string line = "Equipped creature gets +1/+1 as long as you control a Goblin.";
        var reading = Read(line)!;
        reading.Should().NotBeNull();
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), Row("Fixture Blade", EquipmentType, text: line)).Should().Be(reading);
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Blade")!.Value.Call.Should()
            .Contain("Selector.AttachedToMatching").And.Contain("CardSubtype.Goblin").And.Contain("PtFormula.Of(1, 1)");
    }

    // ── The writer ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Equipped creature gets +1/+1 and has trample.", "Artifact — Equipment",
        "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            new LayerPart.PtModify(PtFormula.Of(1, 1)),\n            new LayerPart.Abilities(AbilityChange.AddKeywords(\"Trample\")))))")]
    [InlineData("Equipped creature has deathtouch and lifelink.", "Artifact — Equipment",
        "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            new LayerPart.Abilities(AbilityChange.AddKeywords(\"Deathtouch\", \"Lifelink\")))))")]
    [InlineData("Enchanted creature gets -1/+0 and has first strike.", "Enchantment — Aura",
        "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            new LayerPart.PtModify(PtFormula.Of(-1, 0)),\n            new LayerPart.Abilities(AbilityChange.AddKeywords(\"First strike\")))))")]
    public void WritesEachShapeOfTheLine(string line, string typeLine, string call)
    {
        var reading = Read(line, typeLine)!;
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Blade")!.Value.Call.Should().Be(call);
    }

    [Fact]
    public void LeavesAChangeOfPowerAndToughnessAlone_ToTheWriterOfTheEquippedFamily()
    {
        var reading = Read("Enchanted creature gets -2/-2.", AuraType)!;
        var ability = Family.Define(reading)!.Value.Single();
        _writer.TryWriteAbility(ability, "Fixture Blade").Should().BeNull("one writer for a shape: the equipped family's");
        ((IAbilitySourceWriter)new EquippedCreatureGetsFamily()).TryWriteAbility(ability, "Fixture Blade").Should().NotBeNull();
    }

    [Fact]
    public void WritesNoShapeAnotherWriterWrites()
    {
        foreach (var line in new[] { "Equipped creature gets +1/+1 and has trample.", "Equipped creature has deathtouch and lifelink." })
        {
            var ability = Family.Define(Read(line)!)!.Value.Single();
            ((IAbilitySourceWriter)new EquippedCreatureGetsFamily()).TryWriteAbility(ability, "Fixture Blade")
                .Should().BeNull("the equipped family writes a change of power and toughness alone");
        }
    }

    private static ContinuousEffectDef Effect(params LayerPart[] parts) => ContinuousEffectDef.Of(Selector.AttachedTo, parts);
    private static LayerPart Keywords(params string[] names) => new LayerPart.Abilities(AbilityChange.AddKeywords(names));
    private static LayerPart Change(int p, int t) => new LayerPart.PtModify(PtFormula.Of(p, t));

    [Fact]
    public void RefusesTheNearMisses()
    {
        AbilitySourceCall? Write(AbilityDef ability) => _writer.TryWriteAbility(ability, "Fixture Blade");

        Write(new AbilityDef.Static(Effect(Change(1, 1), Keywords("Trample")))).Should().NotBeNull("the control");
        Write(new AbilityDef.Static(Effect(Keywords("Trample"), Change(1, 1)))).Should().BeNull("the change is printed first");
        Write(new AbilityDef.Static(Effect(Change(1, 1), Keywords("Trample"), Keywords("Flying")))).Should().BeNull("one keyword part");
        Write(new AbilityDef.Static(Effect(Change(1, 1), Change(2, 2), Keywords("Trample")))).Should().BeNull("one change");
        Write(new AbilityDef.Static(Effect(Keywords("Trample", "Trample")))).Should().BeNull("a keyword once");
        Write(new AbilityDef.Static(Effect(Keywords("Ward")))).Should().BeNull("a keyword no line of the family reads");
        Write(new AbilityDef.Static(Effect(new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Keyword("Trample") { Value = 1 }))))).Should().BeNull();
        Write(new AbilityDef.Static(Effect(new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Activated("{T}: Add {G}.")))))).Should().BeNull();
        Write(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source, Keywords("Trample")))).Should().BeNull("another selector");
        Write(new AbilityDef.Static(new ContinuousEffectDef(Selector.AttachedTo, [Keywords("Trample")], DurationDef.UntilEndOfTurn)))
            .Should().BeNull("another duration");
        Write(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source, Keywords("Trample")), characteristicDefining: true)).Should().BeNull();
        Write(new AbilityDef.Keyword("Flying")).Should().BeNull();
    }

    // ── The generated files ──────────────────────────────────────────────

    [Theory]
    [InlineData("Basilisk Collar")]
    [InlineData("Swiftfoot Boots")]
    [InlineData("Loxodon Warhammer")]
    [InlineData("Accorder's Shield")]
    [InlineData("Ramosian Greatsword")]
    [InlineData("Boots of Speed")]
    [InlineData("Crucible of Fire")]
    [InlineData("Undead Warchief")]
    public void TheGeneratedDefinitionHasNoDrift(string name)
    {
        using var folder = new GeneratedFolder();
        var run = folder.RunData("--card", name);
        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        folder.ReadDefinition(name).Should().Be(RequiredCard.Definition(name));
    }
}
