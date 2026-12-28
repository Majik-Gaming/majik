using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class TargetedDamageWriterTests
{
    private static readonly TargetedDamageFamily Family = new();

    private static CardEntity Spell(string text, string type = "Sorcery") =>
        Row("Zz Fixture Flame", type, text, cost: "{2}{R}", power: null, toughness: null);

    private static SpellDef Damage(int amount) =>
        new(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)));

    [Fact]
    public void BatheInDragonfire_GeneratesOneFixedDamageSpellWithOneCreatureTarget()
    {
        var card = Written(Pool("Bathe in Dragonfire"));

        var line = card.Lines.Should().ContainSingle().Subject;
        line.Line.Should().Be(1);
        line.Citation.Should().Be("family:targeted-damage(spell;4;creature)");
        line.Abilities.Should().BeEmpty();
        line.Spell.Should().Be(Damage(4));
        card.Definition.Faces[0].Spell.Should().Be(line.Spell);
        DefinitionSource.Write(card).Should().Contain("CardDefinition.Sorcery(CardName, \"{2}{R}\")")
            .And.Contain(".Spell(static targets => targets.Target(TargetSpec.CreaturePermanent),")
            .And.Contain("new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(4))")
            .And.NotContain("deals 4 damage");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCreatureDamageParagraphInThePool_RoundTripsWithItsAmountSourceAndFace(bool combat)
    {
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var amounts = new List<int>();
        var faces = new List<string>();
        foreach (var row in rows)
        foreach (var line in PrintedLines.Of(row).Where(l => l.Number > 0))
        {
            var name = line.Face ?? row.Name;
            var exact = Regex.Match(line.Text, @"\A(.+) deals ([0-9]+) damage to target (attacking or blocking )?creature\.\z");
            var expected = exact.Success && exact.Groups[1].Value == name
                && (line.Face is null ? IsSpellType(row.TypeLine) : row.Faces.Any(f => f.Name == line.Face && IsSpellType(f.TypeLine)));
            var reading = Family.Read(row, line.RecordText);
            // The other recipients and X are the Api proof's pool check.
            if (!expected && reading is not null && reading.Parameters.Split(';') is var parts
                && (parts[1] == "X" || parts[2] is not ("creature" or "attacking-or-blocking-creature"))) continue;
            if (!expected)
            {
                reading.Should().BeNull($"{row.Name} line {line.Number} is outside the surveyed wording");
                continue;
            }
            if (exact.Groups[3].Success != combat) continue;

            var amount = int.Parse(exact.Groups[2].Value, CultureInfo.InvariantCulture);
            amounts.Add(amount);
            if (line.Face is not null) faces.Add(line.Face);
            var kind = combat ? "attacking-or-blocking-creature" : "creature";
            reading.Should().Be(new LineReading(Family.Name, $"spell;{amount};{kind}", name, line.Face));
            Family.TryRender(reading!).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading!), row).Should().Be(reading);
            var spell = Damage(amount);
            if (combat) spell = new SpellDef(Seq.Of(CombatTarget()), spell.Effect);
            Family.DefineSpell(reading!).Should().Be(spell);
            Family.Define(reading!).Should().BeNull();
            if (combat && row.Layout == "normal" && PrintedLines.Of(row).Count == 2)
                NamedCardFactory.DeclaredDefinitionOf(row.Name).Should().Be(Written(row).Definition);
        }

        amounts.GroupBy(n => n).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).Should()
            .Equal(combat ? [(2, 2), (3, 3), (4, 6), (5, 4)]
                : [(1, 2), (2, 3), (3, 6), (4, 17), (5, 16), (6, 3), (7, 2), (13, 1)]);
        faces.Should().BeEquivalentTo(combat ? ["Razorgrass Ambush", "Response"] : ["Cut", "Dead", "Spew Flame"]);
    }

    private static TargetSpec CombatTarget() => new(
        Selector.Permanents((ObjectFilter.Attacking | new ObjectFilter.Blocking()) & ObjectFilter.Is(CardType.Creature)),
        1, 1, new TargetRules()) { Description = "target attacking or blocking creature" };

    private static bool IsSpellType(string? type) =>
        (type ?? "").Split('—')[0].Split(' ').Any(t => t is "Instant" or "Sorcery");

    [Theory]
    [InlineData("Zz Fixture Flame deals 04 damage to target creature.")]
    [InlineData("Zz Fixture Flame deals 2147483648 damage to target creature.")]
    [InlineData("Zz Fixture Flame deals 0 damage to target creature.")]
    [InlineData("Zz Fixture Flame deals X damage to target creature.")] // no {X} in the cost
    [InlineData("Zz Fixture Flame deals 4 damage to any target.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target creature with toxic.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target creature or player.")]
    [InlineData("Zz Fixture Flame deals 4 damage to up to two target creatures or planeswalkers.")]
    [InlineData("Zz Fixture Flame deals 4 damage to up to one target creature.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target creature. Exile it.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target creature, then draw a card.")]
    [InlineData("Zz Fixture Flame deals X damage to target attacking or blocking creature.")]
    [InlineData("Zz Fixture Flame deals 2147483648 damage to target attacking or blocking creature.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target attacking creature.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target blocking creature.")]
    [InlineData("Zz Fixture Flame deals 4 damage to target attacking or blocking creature. Exile it.")]
    [InlineData("Wrong Name deals 4 damage to target creature.")]
    [InlineData("Choose one —\n• Zz Fixture Flame deals 4 damage to target creature.")]
    [InlineData("LEVEL 1+\nZz Fixture Flame deals 4 damage to target creature.")]
    public void AChangedParagraph_IsOutsideTheFamily(string text)
    {
        var card = Spell(text);
        foreach (var line in PrintedLines.Of(card).Where(l => l.Number > 0))
            Family.Read(card, line.RecordText).Should().BeNull();
        Family.Read(card, "Zz Fixture Flame deals 4 damage to target creature.").Should().BeNull();
    }

    [Theory]
    [InlineData("creature or planeswalker", "creature-or-planeswalker")]
    [InlineData("creature with flying", "creature-with-flying")]
    [InlineData("creature without flying", "creature-without-flying")]
    [InlineData("nonred creature", "nonred-creature")]
    [InlineData("nonwhite creature", "nonwhite-creature")]
    [InlineData("white or blue creature", "white-or-blue-creature")]
    [InlineData("player or planeswalker", "player-or-planeswalker")]
    [InlineData("opponent or planeswalker", "opponent-or-planeswalker")]
    public void EachWiderRecipient_IsReadAndWrittenWithItsOwnTarget(string words, string kind)
    {
        var card = Spell($"Zz Fixture Flame deals 4 damage to target {words}.");
        var reading = Family.Read(card, PrintedLines.Of(card)[1].RecordText);

        reading!.Parameters.Should().Be($"spell;4;{kind}");
        var spell = Family.DefineSpell(reading)!;
        spell.Targets.Should().ContainSingle().Which.Description.Should().Be("target " + words);
        ((IAbilitySourceWriter)Family).TryWriteSpell(spell, "One")!.Should().NotBeNull();
        ((IAbilitySourceWriter)Family).TryWriteSpell(
            new SpellDef(spell.Targets.Count == 1 ? Seq.Of(spell.Targets[0] with { Min = 0 }) : spell.Targets, spell.Effect), "One")
            .Should().BeNull("an optional target is another line");
    }

    [Theory]
    [InlineData("any target", "any-target")]
    [InlineData("target creature", "creature")]
    public void AnnouncedX_IsReadOnlyWithAnXInTheCost(string words, string kind)
    {
        var text = $"Zz Fixture Flame deals X damage to {words}.";
        var card = Row("Zz Fixture Flame", "Sorcery", text, cost: "{X}{R}", power: null, toughness: null);

        var reading = Family.Read(card, text);

        reading!.Parameters.Should().Be($"spell;X;{kind}");
        Family.DefineSpell(reading)!.Effect.Should().Be(
            new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.AnnouncedX));
        Family.Read(Spell(text), text).Should().BeNull("a cost without X announces none (CR 601.2b)");
    }

    [Fact]
    public void TheGeneratorChecksSiblingParagraphsAndTheLayoutSeparately()
    {
        const string damage = "Zz Fixture Flame deals 4 damage to target creature.";
        Refused(Spell(damage + "\nZz unread rules line.")).Should().Equal("line 2 is not read whole by any family");
        var composed = Written(Spell(damage + "\nDraw a card.")).Definition.Faces[0].Spell!;
        composed.Targets.Should().ContainSingle("the two paragraphs are one spell (CR 608.2c)");
        composed.Effect.Should().BeOfType<EffectDef.Instructions>().Which.Steps.Should().HaveCount(2);
        Refused(Spell(damage, "Creature")).Should().Contain("line 1 is not read whole by any family");
        Refused(Pool("Cut // Ribbons")).Should().ContainSingle().Which.Should().Contain("layout split");
    }

    [Fact]
    public void AnyTargetKeepsItsNumericCitationAndItsOwnReader()
    {
        var card = Pool("Shock");
        var text = PrintedLines.Of(card)[1].RecordText;
        var legacy = new DamageToAnyTargetFamily();
        var reading = legacy.Read(card, text);

        Family.Read(card, text).Should().BeNull();
        legacy.Cite(reading!).Should().Be("family:damage-to-any-target(2)");
        legacy.Uncite(legacy.Cite(reading!), card).Should().Be(reading);
    }

    [Theory]
    [InlineData("spell;04;creature")]
    [InlineData("spell;2147483648;creature")]
    [InlineData("spell;0;creature")]
    [InlineData("spell;+4;creature")]
    [InlineData("spell;4 ;creature")]
    [InlineData("spell;4;any")]
    [InlineData("trigger;4;creature")]
    [InlineData("spell;4;creature;")]
    public void NoncanonicalCitationParameters_HaveNoFrameOrPrint(string parameters)
    {
        var reading = new LineReading(Family.Name, parameters, "Zz Fixture Flame");

        Family.TryRender(reading).Should().BeNull();
        Family.DefineSpell(reading).Should().BeNull();
        Family.Uncite(Family.Cite(reading)).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheWriterMatchesTheWholeSpellIncludingItsTargetRulesAndEffectShape(bool combat)
    {
        var writer = (IAbilitySourceWriter)Family;
        var target = combat ? CombatTarget() : TargetSpec.CreaturePermanent;
        var spell = new SpellDef(Seq.Of(target), Damage(4).Effect);

        var call = writer.TryWriteSpell(spell, "One");
        call.Should().NotBeNull();
        call.Should().BeEquivalentTo(writer.TryWriteSpell(spell, "Another"));
        foreach (var targets in new[] { Seq<TargetSpec>.Empty, Seq.Of(target, target), Seq.Of(TargetSpec.AnyTarget()),
                     Seq.Of(TargetSpec.Creature()), Seq.Of(target with { Min = 0 }), Seq.Of(target with { Max = 2 }),
                     Seq.Of(target with { Rules = target.Rules with { NotItsSource = true } }) })
            writer.TryWriteSpell(new SpellDef(targets, spell.Effect), "Fixture").Should().BeNull();

        var attacking = ObjectFilter.Attacking;
        var blocking = new ObjectFilter.Blocking();
        var creature = ObjectFilter.Is(CardType.Creature);
        foreach (var wrong in new[] { attacking & blocking & creature, attacking & creature, blocking & creature,
                     attacking | blocking, creature })
            writer.TryWriteSpell(new SpellDef(Seq.Of(CombatTarget() with { Filter = Selector.Permanents(wrong) }),
                spell.Effect), "Fixture").Should().BeNull();

        foreach (var effect in new EffectDef[] { Damage(0).Effect, Damage(-1).Effect,
                     new EffectDef.DealDamage(new Affected.Target(1), new QuantityDef.Fixed(4)),
                     new EffectDef.DealDamage(new Affected.Target(0, Distributive: true), new QuantityDef.Fixed(4)),
                     new EffectDef.Sequence(Seq.Of(spell.Effect, new EffectDef.Draw(new QuantityDef.Fixed(1)))) })
            writer.TryWriteSpell(new SpellDef(spell.Targets, effect), "Fixture").Should().BeNull();
    }

    [Fact]
    public void TheGeneratedFileIsByteStable_AndTheCompiledDefinitionMatches()
    {
        var row = Pool("Bathe in Dragonfire");
        using var folder = new GeneratedFolder();
        var run = folder.RunData("--card", row.Name);

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        var file = GeneratedFolder.DataFile(row.Name);
        var bytes = File.ReadAllBytes(Path.Combine(folder.Path, file));
        folder.ReadDefinition(row.Name).Should().Be(RequiredCard.Definition(row.Name));
        folder.RunData("--card", row.Name, "--check").Output.Should().Contain("1 unchanged");
        File.ReadAllBytes(Path.Combine(folder.Path, file)).Should().Equal(bytes);
    }
}
