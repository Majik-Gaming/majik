using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5962, the whole line "Landfall — Whenever a land you control enters, this creature gets +P/+T until end of turn."
/// (CR 603.6a, 207.2c, 611.2c, 613.4c): the shapes it reads, the near misses it must not, the front of a modal
/// double-faced card (CR 712.1), the render and the citation, and the one definition it stands for.
/// </summary>
[Trait("NotAGuard", "unit tests of the reader; the guards over the pool are ReaderGuardTests and LandfallPumpProofTests")]
public sealed class LandfallPumpFamilyTests
{
    private const string Head = "Landfall — Whenever a land you control enters, ";
    private static readonly LandfallPumpFamily Family = new();

    private static CardEntity Hound(string typeLine = "Creature — Dog", string name = "Fixture Hound", string? text = null) =>
        WriterTestKit.Row(name, typeLine, text: text ?? Pump("this creature"), power: "1", toughness: "1");

    private static string Pump(string self, string bonus = "+2/+2") => $"{Head}{self} gets {bonus} until end of turn.";

    private static LineReading? ReadHound(string line, string typeLine = "Creature — Dog", string name = "Fixture Hound") =>
        Family.Read(Hound(typeLine, name, line), line);

    private static CardEntity Mammoth(string layout = "modal_dfc", string backType = "Land", string frontType = "Creature — Elephant",
        string bonus = "+2/+2", string self = "this creature")
    {
        var card = WriterTestKit.Row("Fixture Mammoth // Fixture Valley", $"{frontType} // {backType}",
            power: null, toughness: null, layout: layout);
        card.Faces =
        [
            new CardEntityFace("Fixture Mammoth", "{1}{G}{G}", frontType, Pump(self, bonus), "3", "3"),
            new CardEntityFace("Fixture Valley", null, backType, null),
        ];
        return card;
    }

    // ── What it reads ───────────────────────────────────────────────────

    [Theory]
    [InlineData("+2/+2", "2;2")]
    [InlineData("+1/+1", "1;1")]
    [InlineData("+1/+0", "1;0")]
    [InlineData("+2/+0", "2;0")]
    [InlineData("+10/+3", "10;3")]
    [InlineData("+999999999/+999999999", "999999999;999999999")]
    public void TheFixedBonus_IsTheParameters(string bonus, string parameters)
    {
        var reading = ReadHound(Pump("this creature", bonus));

        reading.Should().Be(new LineReading("landfall-pump", parameters, WholeLineFamily.OwnName));
        Family.TryRender(reading!).Should().Be(Pump("~", bonus));
        Family.Cite(reading!).Should().Be($"family:landfall-pump({parameters})").And.NotContain(",");
    }

    [Theory]
    [InlineData("Creature — Dog")]
    [InlineData("Artifact Creature — Construct")]
    [InlineData("Legendary Creature — Bird")]
    [InlineData("Enchantment Creature — Spirit")]
    [InlineData("Land Creature — Forest Dryad")]
    public void AnyCreatureCard_ReadsIt(string typeLine) =>
        ReadHound(Pump("this creature"), typeLine)!.Parameters.Should().Be("2;2");

    [Fact]
    public void TheCardsOwnName_AndALegendarysShortName_AreTheSameReading()
    {
        var plain = Family.Read(Hound(), Pump("this creature"));

        ReadHound(Pump("Fixture Hound")).Should().Be(plain);
        ReadHound(Pump("Choco"), "Legendary Creature — Bird", "Choco, Fixture Seeker").Should().Be(plain);
        ReadHound(Pump("Choco, Fixture Seeker"), "Legendary Creature — Bird", "Choco, Fixture Seeker").Should().Be(plain);
        ReadHound(Pump("Ambrosia Fixture"), "Legendary Creature — Human", "Ambrosia Fixture").Should().Be(plain);
    }

    [Fact]
    public void ReminderText_IsNotRulesText()
    {
        var line = Pump("this creature") + " (A reminder.)";
        ReadHound(line).Should().NotBeNull();
    }

    // ── What it refuses ─────────────────────────────────────────────────

    [Theory]
    // The bonus
    [InlineData("gets +0/+0 until end of turn.")]
    [InlineData("gets +0/+2 until end of turn.")]
    [InlineData("gets +2/+2")]
    [InlineData("gets +2/+2 until end of turn")]
    [InlineData("gets +02/+2 until end of turn.")]
    [InlineData("gets +2/+02 until end of turn.")]
    [InlineData("gets +2/-2 until end of turn.")]
    [InlineData("gets -2/-2 until end of turn.")]
    [InlineData("gets +1000000000/+1 until end of turn.")]
    [InlineData("gets +99999999999999999999/+1 until end of turn.")]
    [InlineData("gets +X/+X until end of turn.")]
    [InlineData("gets +1/+X until end of turn, where X is its power.")]
    [InlineData("gets +2/+2 until your next turn.")]
    [InlineData("gets +2/+2 until end of combat.")]
    [InlineData("gets +2/+2.")]
    [InlineData("gets +2/+2 and gains trample until end of turn.")]
    [InlineData("gets +2/+2 until end of turn. Then untap it.")]
    [InlineData("gets +2/+2 until end of turn for each creature you control.")]
    [InlineData("gets +2/+2 until end of turn if you control a Forest.")]
    [InlineData("gets +2/+2 until end of turn twice.")]
    [InlineData("gets +2/+2 and +1/+1 until end of turn.")]
    [InlineData("gets +1/+1 until end of turn and +1/+1 until your next turn.")]
    [InlineData("gets +2 /+2 until end of turn.")]
    [InlineData("get +2/+2 until end of turn.")]
    [InlineData("gains +2/+2 until end of turn.")]
    [InlineData("gets two +1/+1 counters until end of turn.")]
    [InlineData("gets +2/+2 counters.")]
    // The recipient
    [InlineData("target creature gets +2/+2 until end of turn.")]
    [InlineData("equipped creature gets +2/+2 until end of turn.")]
    [InlineData("enchanted creature gets +2/+2 until end of turn.")]
    [InlineData("another creature gets +2/+2 until end of turn.")]
    [InlineData("creatures you control get +2/+2 until end of turn.")]
    [InlineData("each creature you control gets +2/+2 until end of turn.")]
    [InlineData("it gets +2/+2 until end of turn.")]
    [InlineData("that creature gets +2/+2 until end of turn.")]
    [InlineData("this land gets +2/+2 until end of turn.")]
    [InlineData("this artifact gets +2/+2 until end of turn.")]
    [InlineData("a Stray Dog gets +2/+2 until end of turn.")]
    [InlineData("Fixture Hound and target creature get +2/+2 until end of turn.")]
    [InlineData("Another Hound gets +2/+2 until end of turn.")]
    [InlineData("Fixture Hound Jr. gets +2/+2 until end of turn.")]
    public void ADifferentBonusOrRecipient_IsNotThisFamilys(string effect) =>
        ReadHound($"{Head}{effect}").Should().BeNull();

    [Theory]
    // The label and the trigger
    [InlineData("Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall - Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — When a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land enters under your control, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters tapped, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land an opponent controls enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a basic land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever one or more lands you control enter, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters, you may have this creature get +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters, if you control a Forest, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn. Draw a card.")]
    [InlineData("Landfall — Whenever a land you control enters, draw a card. This creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters, you gain 2 life.")]
    [InlineData("Threshold — Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Raid — Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Flying, landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    [InlineData("Landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn. Landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn.")]
    public void ADifferentLabelOrTrigger_IsNotThisFamilys(string line) =>
        ReadHound(line).Should().BeNull();

    [Theory]
    [InlineData("Land")]
    [InlineData("Artifact")]
    [InlineData("Enchantment")]
    [InlineData("Artifact — Vehicle")]
    [InlineData("Planeswalker — Fixture")]
    [InlineData("Instant")]
    [InlineData("Sorcery")]
    [InlineData("Kindred Instant — Dog")]
    public void ACardThatIsNoCreature_IsNotThisFamilys(string typeLine) =>
        ReadHound(Pump("this creature"), typeLine).Should().BeNull();

    [Fact]
    public void ALineWithAFaceNameOnAOneFaceCard_IsNotThisFamilys()
    {
        Family.Read(Hound(), "Fixture Hound: " + Pump("this creature")).Should().BeNull();
        Family.Read(Hound(), "Fixture Valley: " + Pump("this creature")).Should().BeNull();
        Family.Read(Hound(), "~: " + Pump("this creature")).Should().BeNull();
    }

    [Fact]
    public void ANullCard_ReadsNothing() =>
        Family.Read(null, Pump("this creature")).Should().BeNull();

    [Fact]
    public void AnOtherNameInsideTheLine_IsNotTheSelfReference()
    {
        // A name that is the card's only in the longer form it is named in ("named ...") or as part of another word.
        Family.Read(Hound(), Pump("Fixture Hounds")).Should().BeNull();
        Family.Read(Hound(), Pump("Fixture Hound's Friend")).Should().BeNull();
    }

    // ── The front of a modal double-faced card (CR 712.1) ───────────────

    [Fact]
    public void TheFrontsLine_IsReadWithItsFace_AndRendersWithIt()
    {
        var card = Mammoth();
        var reading = Family.Read(card, "Fixture Mammoth: " + Pump("this creature"));

        reading.Should().Be(new LineReading("landfall-pump", "front;2;2", WholeLineFamily.OwnName));
        Family.TryRender(reading!).Should().Be("~: " + Pump("~"));
        Family.Read(card, Family.TryRender(reading!)!).Should().BeNull("the render has an abstract self-reference");
        Family.Read(Mammoth(self: "Fixture Mammoth"), "Fixture Mammoth: " + Pump("Fixture Mammoth")).Should().Be(reading);
        Family.Cite(reading!).Should().Be("family:landfall-pump(front;2;2)");
        Family.Uncite("family:landfall-pump(front;2;2)", card).Should().Be(reading);
    }

    [Theory]
    [InlineData("+1/+0", "front;1;0")]
    [InlineData("+3/+3", "front;3;3")]
    public void TheFronts_BonusIsInTheParameters(string bonus, string parameters) =>
        Family.Read(Mammoth(bonus: bonus), "Fixture Mammoth: " + Pump("this creature", bonus))!.Parameters.Should().Be(parameters);

    [Fact]
    public void TheBacksLine_IsNeverRead()
    {
        // The same words under the back's name, and with no face named at all.
        Family.Read(Mammoth(), "Fixture Valley: " + Pump("this creature")).Should().BeNull();
        Family.Read(Mammoth(), Pump("this creature")).Should().BeNull();
        Family.Read(Mammoth(), "Fixture Mammoth: " + Pump("Fixture Valley")).Should().BeNull();
        Family.Read(Mammoth(), "Fixture Mammoth: " + Pump("this land")).Should().BeNull();
        Family.Uncite("family:landfall-pump(front;2;2)", Hound()).Should().BeNull();
        Family.Uncite("family:landfall-pump(2;2)", Mammoth()).Should().BeNull();
    }

    [Theory]
    [InlineData("modal_dfc", "Land", "Land")]
    [InlineData("modal_dfc", "Land", "Artifact")]
    [InlineData("modal_dfc", "Land", "Enchantment — Aura")]
    [InlineData("transform", "Land", "Creature — Elephant")]
    [InlineData("split", "Land", "Creature — Elephant")]
    [InlineData("adventure", "Land", "Creature — Elephant")]
    [InlineData("normal", "Land", "Creature — Elephant")]
    public void OnlyAModalFaceThatIsACreature_IsAFront(string layout, string backType, string frontType) =>
        Family.Read(Mammoth(layout, backType, frontType), "Fixture Mammoth: " + Pump("this creature")).Should().BeNull();

    [Fact]
    public void ACreatureOnTheBack_IsNotTheFront()
    {
        var card = Mammoth();
        card.Faces = [card.Faces[1], card.Faces[0]];
        Family.Read(card, "Fixture Mammoth: " + Pump("this creature")).Should().BeNull();
    }

    [Fact]
    public void AModalCardOfOtherShapes_IsNotAFront()
    {
        var three = Mammoth();
        three.Faces = [.. three.Faces, new CardEntityFace("Third", null, "Land")];
        Family.Read(three, "Fixture Mammoth: " + Pump("this creature")).Should().BeNull();

        var none = Mammoth();
        none.Faces = [];
        Family.Read(none, "Fixture Mammoth: " + Pump("this creature")).Should().BeNull();
    }

    [Fact]
    public void AFrontLineOfAnotherFamily_IsNotThisFamilys() =>
        Family.Read(Mammoth(), "Fixture Mammoth: Flying").Should().BeNull();

    // ── The render and the citation ─────────────────────────────────────

    [Theory]
    [InlineData("2;2", null)]
    [InlineData("0;2", "~")]
    [InlineData("02;2", "~")]
    [InlineData("2;02", "~")]
    [InlineData("2;-1", "~")]
    [InlineData("+2;2", "~")]
    [InlineData("2", "~")]
    [InlineData("2;2;2", "~")]
    [InlineData("", "~")]
    [InlineData("x;2;2", "~")]
    [InlineData("front", "~")]
    [InlineData("front;2", "~")]
    [InlineData("front;0;1", "~")]
    [InlineData("front;2;2;2", "~")]
    [InlineData("Front;2;2", "~")]
    [InlineData("2;2", "this creature")]
    [InlineData("2;2", "")]
    [InlineData("1000000000;1", "~")]
    [InlineData("1;1000000000", "~")]
    [InlineData("1; 1", "~")]
    [InlineData("1 ;1", "~")]
    public void AReadingTheFamilyDoesNotCarry_RendersNothing_AndDefinesNothing(string parameters, string? self)
    {
        var reading = new LineReading("landfall-pump", parameters, self);

        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
        Family.Uncite($"family:landfall-pump({parameters})").Should().BeNull();
    }

    [Fact]
    public void ARestOrAnotherFamilysReading_RendersNothing()
    {
        Family.TryRender(new LineReading("landfall-pump", "2;2", "~", "x")).Should().BeNull();
        Family.TryRender(new LineReading("enters-gain-life", "2;2", "~")).Should().BeNull();
        Family.Define(new LineReading("enters-gain-life", "2;2", "~")).Should().BeNull();
        Family.Define(new LineReading("landfall-pump", "2;2", "~", "x")).Should().BeNull();
    }

    [Theory]
    [InlineData("2;2", "2;2")]
    [InlineData("front;1;0", "1;0")]
    public void ACitation_ReadsBackToTheSameReading(string parameters, string bonus)
    {
        var stats = bonus.Split(';');
        var printedBonus = $"+{stats[0]}/+{stats[1]}";
        var host = parameters.StartsWith("front;", StringComparison.Ordinal)
            ? Mammoth(bonus: printedBonus) : Hound(text: Pump("this creature", printedBonus));
        var reading = Family.Uncite($"family:landfall-pump({parameters})", host);

        reading.Should().Be(new LineReading("landfall-pump", parameters, WholeLineFamily.OwnName));
        Family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(
            LandfallPumpFamily.Ability(int.Parse(bonus.Split(';')[0]), int.Parse(bonus.Split(';')[1])));
    }

    [Fact]
    public void ACitationOfAnotherFamilyOrOfNoParameters_IsNoReading()
    {
        Family.Uncite("family:enters-gain-life(2)").Should().BeNull();
        Family.Uncite("landfall-pump(2;2)").Should().BeNull();
        Family.Uncite("family:landfall-pump(2;2").Should().BeNull();
        Family.Uncite("family:landfall-pump()").Should().BeNull();
    }

    [Theory]
    [InlineData("2;2", "power and toughness")]
    [InlineData("1;1", "power and toughness")]
    [InlineData("1;0", "power only")]
    [InlineData("2;0", "power only")]
    [InlineData("front;2;2", "power and toughness")]
    [InlineData("front;1;0", "power only")]
    public void TheToughnessTheBonusLeavesAlone_IsItsPartition(string parameters, string partition) =>
        LandfallPumpFamily.PartitionOf(new LineReading("landfall-pump", parameters, "~")).Should().Be(partition);

    // ── The definition ──────────────────────────────────────────────────

    [Theory]
    [InlineData("2;2", 2, 2)]
    [InlineData("1;0", 1, 0)]
    [InlineData("front;1;1", 1, 1)]
    public void TheLine_DefinesOneUntargetedSelfPump(string parameters, int power, int toughness)
    {
        var defined = Family.Define(new LineReading("landfall-pump", parameters, "~"))!.Value;

        var ability = defined.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Subject;
        ability.When.Should().Be(TriggerDef.ObjectEnters.Landfall);
        ability.Targets.Count.Should().Be(0);
        ability.Effect.Should().Be(new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(power),
            new QuantityDef.Fixed(toughness), DurationDef.UntilEndOfTurn));
    }

    [Fact]
    public void TheSourceOfTheDefinition_IsOneBuilderCall()
    {
        var card = DefinitionGenerator.Generate(WriterTestKit.Row("Zz Fixture Rover", "Artifact Creature — Construct",
            text: Pump("this creature", "+1/+0"), cost: "{4}", power: "2", toughness: "2"));

        card.Refusals.Should().BeEmpty();
        var source = DefinitionSource.Write(card.Card!);
        source.Should().Contain(".WithType(CardType.Artifact)").And.Contain(
            ".WithAbility(new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall, EffectDef.Pump(new Affected.ThisObject(), "
            + "new QuantityDef.Fixed(1), new QuantityDef.Fixed(0))));\n");
        source.Should().NotContain("Landfall \u2014").And.NotContain("until end of turn");
    }

    [Fact]
    public void AKeywordBesideTheLine_IsWrittenInPrintedOrder()
    {
        var card = DefinitionGenerator.Generate(WriterTestKit.Row("Zz Fixture Trampler", "Creature — Beast",
            text: "Trample\n" + Pump("this creature", "+1/+0"), cost: "{3}{G}", power: "4", toughness: "4"));

        card.Refusals.Should().BeEmpty();
        card.Card!.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Trample"),
            LandfallPumpFamily.Ability(1, 0));
        DefinitionSource.Write(card.Card).Should().Contain(".WithKeyword(\"Trample\")\n        .WithAbility(new TriggeredAbilityDef(");
    }

    [Fact]
    public void AModalFront_GetsNoGeneratedDefinition() =>
        DefinitionGenerator.Generate(Mammoth()).Should().Match<GenerationResult>(r =>
            r.Card == null && r.Refusals.Single().Contains("modal_dfc", StringComparison.Ordinal));

    [Fact]
    public void AnotherPumpFrame_HasNoSourceCall()
    {
        // Another trigger, another duration and a target the effect does not use leave no writer with a call for them.
        // The other two are lines the triggered frame reads (#6296), so that writes them.
        var card = DefinitionGenerator.Generate(WriterTestKit.Row("Zz Fixture Plain", "Creature — Dog",
            text: null, cost: "{1}", power: "1", toughness: "1")).Card!;
        var pump = LandfallPumpFamily.Ability(1, 1);
        var conditional = new DurationDef.Conditional([new(DurationObject.Source, DurationState.OnBattlefield)]);
        TriggeredAbilityDef[] others =
        [
            new(new TriggerDef.AttacksSelf(), pump.Effect),
            new(pump.When, pump.Effect, Seq.Of(TargetSpec.CreaturePermanent)),
            new(pump.When, new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(1),
                new QuantityDef.Fixed(1), conditional)),
            new(pump.When, EffectDef.Pump(new Affected.Target(0), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1)),
                Seq.Of(TargetSpec.CreaturePermanent)),
            new(pump.When, EffectDef.Pump(new Affected.ThisObject("Zz"), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1))),
        ];
        var written = new List<int>();
        foreach (var ability in others)
        {
            var other = card with
            {
                Definition = CardDefinition.Creature("Zz Fixture Plain", "{1}", 1, 1).WithAbility(ability).Build(),
            };
            try
            {
                DefinitionSource.Write(other);
                written.Add(Array.IndexOf(others, ability));
            }
            catch (NotSupportedException)
            {
            }
        }
        written.Should().Equal(3, 4);
    }
}
