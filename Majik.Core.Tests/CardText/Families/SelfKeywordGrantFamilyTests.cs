using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the whole-line reader")]
public sealed class SelfKeywordGrantFamilyTests
{
    private const string Body = "{B}: This creature gains deathtouch until end of turn.";
    private readonly SelfKeywordGrantFamily _family = new();

    private static CardEntity Creature(string text) =>
        new() { Name = "Fixture", TypeLine = "Creature", OracleText = text };

    [Theory]
    [InlineData("{X}", "Flying", "This creature")]
    [InlineData("{U}", "Flying", "~")]
    [InlineData("{U}", "Ward {2}", "This creature")]
    public void AFactoryCannotBindAnUnsupportedGrant(string cost, string keyword, string self)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears");
        Assert.Throws<ArgumentException>(() => SelfKeywordGrantFamily.Printed(card, game.Alice, cost, keyword, self));
    }

    [Fact]
    public void ReadsTheWholeUnconditionalParagraphWithoutItsReminder()
    {
        var text = Body + " (Reminder.)";
        var card = Creature(text);
        var reading = new LineReading("self-keyword-grant", "{B};Deathtouch", "This creature");
        _family.Read(card, text).Should().Be(reading);
        _family.TryRender(reading).Should().Be(Body);
        _family.Uncite("family:self-keyword-grant({B};Deathtouch)", card).Should().Be(reading);
        _family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{B}")), default,
                EffectDef.Grant(Affected.ThisObject.ThisCreature, "Deathtouch"), TimingDef.AnyTime));
    }

    [Theory]
    [InlineData("Deathtouch")]
    [InlineData("Flying")]
    [InlineData("First strike")]
    [InlineData("Double strike")]
    [InlineData("Reach")]
    [InlineData("Menace")]
    [InlineData("Vigilance")]
    [InlineData("Haste")]
    [InlineData("Trample")]
    [InlineData("Lifelink")]
    [InlineData("Shroud")]
    [InlineData("Hexproof")]
    [InlineData("Indestructible")]
    [InlineData("Shadow")]
    [InlineData("Fear")]
    [InlineData("Islandwalk")]
    [InlineData("Mountainwalk")]
    [InlineData("Infect")]
    [InlineData("Protection from red")]
    public void ReadsEachKeywordTheFamilyOwnsInItsPrintedSpelling(string keyword)
    {
        var text = $"{{1}}{{R/W}}: This creature gains {keyword.ToLowerInvariant()} until end of turn.";
        var reading = new LineReading("self-keyword-grant", "{1}{R/W};" + keyword, "This creature");
        _family.Read(Creature(text), text).Should().Be(reading);
        _family.TryRender(reading).Should().Be(text);
        _family.Define(reading)!.Value.Should().ContainSingle().Which.Should().Be(
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}{R/W}")), default,
                EffectDef.Grant(Affected.ThisObject.ThisCreature, keyword), TimingDef.AnyTime));
    }

    [Theory]
    [InlineData("Fixture, the Guardian", "Fixture, the Guardian")]
    [InlineData("Fixture", "Fixture, the Guardian")]
    [InlineData("Fixture", "Fixture the Guardian")]
    public void ReadsTheCardsOwnNameOrItsShortenedNameAsTheSource(string spelling, string name)
    {
        var text = $"{{W}}: {spelling} gains first strike until end of turn.";
        var card = new CardEntity { Name = name, TypeLine = "Legendary Creature — Bird", OracleText = text };
        var reading = new LineReading("self-keyword-grant", "{W};First strike", spelling);
        _family.Read(card, text).Should().Be(reading);
        _family.TryRender(reading).Should().Be(text);
        _family.Uncite("family:self-keyword-grant({W};First strike)", card).Should().Be(reading);
    }

    [Theory]
    [InlineData("Another Name")]
    [InlineData("Fixture, the")]
    [InlineData("Guardian")]
    public void ANameThatIsNotTheCardsOwnIsNotTheSource(string spelling)
    {
        var text = $"{{W}}: {spelling} gains first strike until end of turn.";
        var card = new CardEntity { Name = "Fixture, the Guardian", TypeLine = "Legendary Creature — Bird", OracleText = text };
        _family.Read(card, text).Should().BeNull();
    }

    [Theory]
    [InlineData("{X}")]
    [InlineData("{T}")]
    [InlineData("{E}")]
    [InlineData("{2147483648}")]
    [InlineData("{2147483647}{B}")]
    [InlineData("{2147483647}{C}")]
    [InlineData("{B}, {T}")]
    [InlineData("{B}, Discard a card")]
    [InlineData("{B}, Sacrifice this creature")]
    [InlineData("{B}, Remove a +1/+1 counter from this creature")]
    [InlineData("Pay 2 life")]
    [InlineData("{B}, Pay 2 life")]
    [InlineData("{+1}")]
    [InlineData("{-1}")]
    public void RefusesOtherCosts(string cost) => Refuses(cost + Body[3..]);

    [Theory]
    [InlineData("Target creature gains deathtouch until end of turn.")]
    [InlineData("Enchanted creature gains deathtouch until end of turn.")]
    [InlineData("~ gains deathtouch until end of turn.")]
    [InlineData("This creature gains deathtouch and reach until end of turn.")]
    [InlineData("This creature gains deathtouch.")]
    [InlineData("This creature gains deathtouch until end of turn. Activate only as a sorcery.")]
    [InlineData("This creature gains deathtouch until end of turn and you draw a card.")]
    [InlineData("This creature gets +1/+1 and gains deathtouch until end of turn.")]
    [InlineData("This creature gains first strike and double strike until end of turn.")]
    [InlineData("This creature gains flying and reach until end of turn.")]
    [InlineData("This creature gains first strike until your next turn.")]
    [InlineData("This creature gains first strike until end of combat.")]
    [InlineData("This creature gains first strike this turn.")]
    [InlineData("This creature gains “flying” until end of turn.")]
    [InlineData("Creatures you control gain flying until end of turn.")]
    [InlineData("This creature gains flying until end of turn if you control a Mountain.")]
    [InlineData("This creature gains protection from white until end of turn.")]
    [InlineData("This creature gains protection from a color of your choice until end of turn.")]
    [InlineData("This creature gains hexproof from red until end of turn.")]
    [InlineData("This creature gains swampwalk until end of turn.")]
    [InlineData("Transform this creature.")]
    [InlineData("This creature gains bushido 1 until end of turn.")]
    [InlineData("This creature gains ward {2} until end of turn.")]
    [InlineData("This creature gains banding until end of turn.")]
    [InlineData("This creature gains Flying until end of turn.")]
    public void RefusesOtherEffects(string effect) => Refuses("{B}: " + effect);

    [Theory]
    [InlineData("LEVEL 2-3\n2/2\n")]
    [InlineData("STATION 2\n")]
    [InlineData("Choose one —\n• ")]
    [InlineData("Solved — ")]
    [InlineData("Threshold — ")]
    [InlineData("Fixture — ")]
    [InlineData("Invented face: ")]
    [InlineData("This creature has “")]
    public void AnEmbeddedAbilityIsNotItsOwnParagraph(string prefix)
    {
        var text = prefix + Body + (prefix.EndsWith('“') ? "”" : "");
        var card = Creature(text);
        _family.Read(card, Body).Should().BeNull();
        _family.Read(card, text).Should().BeNull();
    }

    [Fact]
    public void AFaceReferenceMustNameThatFace()
    {
        var line = Body.Replace("This creature", "Back", StringComparison.Ordinal);
        var card = new CardEntity
        {
            Name = "Front // Back",
            TypeLine = "Creature // Creature",
            Faces =
            [
                new("Front", TypeLine: "Creature", OracleText: line),
                new("Back", TypeLine: "Creature", OracleText: line),
            ],
        };
        _family.Read(card, line).Should().BeNull();
        _family.Read(card, "Front: " + line).Should().BeNull();
        _family.Read(card, "Back: " + line).Should().Be(new LineReading("self-keyword-grant", "{B};Deathtouch", "Back", "Back"));
    }

    [Fact]
    public void AProofCitationCannotChooseBetweenDistinctSpellings()
    {
        var named = Body.Replace("This creature", "Fixture", StringComparison.Ordinal);
        _family.Uncite("family:self-keyword-grant({B};Deathtouch)", Creature(Body + "\n" + named)).Should().BeNull();
    }

    private void Refuses(string line) => _family.Read(Creature(line), line).Should().BeNull();
}
