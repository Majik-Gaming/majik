using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6234 — the definition form and the writer of "[costs]: [one object] can't be blocked / block / attack or block
/// this turn." (CR 602.2, 508.1c, 509.1b): each cost, subject, verb and rider of the pool survives the round trip from the
/// printed line to the written frame.</summary>
[Trait("NotAGuard", "unit tests of one family's definition form and writer, the command over a folder of its own")]
public sealed class CombatRestrictionThisTurnWriterTests
{
    private static readonly CombatRestrictionThisTurnFamily Family = new();

    private static CardEntity Creature(string line, string type = "Creature — Bird") => Row("Zz Fixture Warden", type, line);

    [Theory]
    [InlineData("{T}: Target creature can't be blocked this turn.", "activated;{T};target creature;can't be blocked")]
    [InlineData("{1}{R}: Target creature can't block this turn.", "activated;{1}{R};target creature;can't block")]
    [InlineData("{2}{W}, {T}: Target creature can't attack or block this turn.",
        "activated;{2}{W}, {T};target creature;can't attack or block")]
    [InlineData("{T}, Sacrifice this creature: Target creature can't block this turn.",
        "activated;{T}, Sacrifice this creature;target creature;can't block")]
    [InlineData("{T}, Discard a card: Target creature can't be blocked this turn.",
        "activated;{T}, Discard a card;target creature;can't be blocked")]
    [InlineData("{T}, Sacrifice an artifact: Target creature can't block this turn.",
        "activated;{T}, Sacrifice an artifact;target creature;can't block")]
    [InlineData("{1}{U}, {T}: This creature can't be blocked this turn.", "activated;{1}{U}, {T};this;can't be blocked")]
    [InlineData("Cunning Action — {3}{U}: This creature can't be blocked this turn.",
        "activated;Cunning Action — {3}{U};this;can't be blocked")]
    [InlineData("{T}: Another target creature with power 2 or less can't be blocked this turn.",
        "activated;{T};another target creature with power 2 or less;can't be blocked")]
    [InlineData("{T}: Target Goblin, Orc, or Pirate can't be blocked this turn.",
        "activated;{T};target Goblin, Orc, or Pirate;can't be blocked")]
    [InlineData("{1}, {T}: Up to one target creature can't be blocked this turn.",
        "activated;{1}, {T};up to one target creature;can't be blocked")]
    [InlineData("{3}, {T}: Target creature can't block this turn. Activate only as a sorcery.",
        "activated;{3}, {T};target creature;can't block;Activate only as a sorcery.")]
    public void ALine_IsWrittenWithItsOwnFrameAndCitation(string line, string parameters)
    {
        var row = Creature(line);

        var card = Written(row);

        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, row, out _);
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(frame);
        card.Lines.Should().ContainSingle().Which.Citation.Should().Be($"family:combat-restriction-this-turn({parameters.Replace(',', '+')})");
        var reading = Family.Uncite(card.Lines[0].Citation!, row);
        reading.Should().NotBeNull();
        Family.Define(reading!)!.Value.Should().ContainSingle().Which.Should().Be(frame);
        DefinitionSource.Write(card).Should().Contain("new EffectDef.RestrictCombat(");
    }

    [Theory]
    // A mana-only activation on its own source is Majik-Gaming/majik#6101's row.
    [InlineData("{1}{U}: This creature can't be blocked this turn.")]
    // A group is judged each time it is asked (CR 611.2c): not this family's shape.
    [InlineData("{T}: Creatures you control can't be blocked this turn.")]
    [InlineData("{T}: Target creature can't be blocked this turn except by Walls.")]
    [InlineData("{T}: Target creature can't block this turn and gets +1/+1.")]
    [InlineData("{T}: Two target creatures can't block this turn.")]
    [InlineData("{T}: Target creature can't attack this turn.")]
    [InlineData("When this creature enters, target creature can't block this turn.")]
    [InlineData("{T}: Target creature can't be blocked this combat.")]
    [InlineData("{T}: Target creature can't block until your next turn.")]
    [InlineData("{T}: Target creature can't attack or block this turn if able.")]
    [InlineData("{T}: Target creature can't block this turn and becomes a Coward.")]
    [InlineData("{T}: Creatures can't be blocked by more than one creature this turn.")]
    [InlineData("{T}: Target creature can't block this turn. Activate only if you own a card in exile.")]
    public void ALineOfAnotherShape_IsNotRead(string line)
    {
        var row = Creature(line);

        Family.Read(row, line).Should().BeNull();
    }

    [Fact]
    public void ASpell_IsNotRead()
    {
        var line = "{T}: Target creature can't block this turn.";

        Family.Read(Creature(line, "Instant"), line).Should().BeNull();
    }
}
