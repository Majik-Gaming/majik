using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The shared frame of a spell paragraph (<see cref="SpellLineFamily"/>): the paragraph is read beside the card's other
/// lines, which are their families' to prove, and a paragraph that leans on another one is not read.</summary>
[Trait("Category", "Guard")]
public sealed class SpellLineFamilyTests
{
    private const string Removal = "Exile target nonland permanent.";
    private const string Return = "Return target creature card from your graveyard to your hand.";
    private const string Damage = "Zz Fixture Spell deals 3 damage to target creature.";
    private const string Cycling = "Cycling {2} ({2}, Discard this card: Draw a card.)";

    private static readonly WholeLineFamily[] Families =
        [new TargetedRemovalSpellFamily(), new GraveyardReturnSpellFamily(), new TargetedDamageFamily()];

    private static CardEntity Spell(string text, string type = "Instant") =>
        Row("Zz Fixture Spell", type, text, cost: "{2}{B}", power: null, toughness: null);

    [Theory]
    [InlineData(Removal)]
    [InlineData(Return)]
    [InlineData(Damage)]
    public void AParagraphBesideACyclingLine_IsReadAndTheCardGetsBoth(string paragraph)
    {
        var card = Written(Spell($"{paragraph}\n{Cycling}"));

        card.Lines.Should().HaveCount(2);
        card.Lines[0].Spell.Should().Be(Written(Spell(paragraph)).Lines.Single().Spell);
        card.Definition.Faces[0].Abilities.Should().ContainSingle();
    }

    [Theory]
    [InlineData(Removal)]
    [InlineData(Return)]
    [InlineData(Damage)]
    public void AParagraphBesideAnUnreadLine_LeavesTheCardRefusedForThatLineAlone(string paragraph) =>
        Refused(Spell($"{paragraph}\nZz an unread sentence.")).Should().ContainSingle()
            .Which.Should().Contain("line 2").And.Contain("not read whole");

    [Theory]
    [InlineData("Destroy that creature.")]
    [InlineData("Destroy that creature instead.")]
    [InlineData("Exile the chosen creature.")]
    [InlineData("If this spell was kicked, destroy target creature.")]
    [InlineData("Destroy target creature dealt damage this way.")]
    [InlineData("Return that card from your graveyard to your hand.")]
    public void AParagraphThatLeansOnAnother_IsNotRead(string paragraph)
    {
        var card = Spell($"Exile target creature.\n{paragraph}");

        foreach (var family in Families)
            family.Read(card, paragraph).Should().BeNull($"{family.Name} cannot say what \"{paragraph}\" leans on");
    }

    [Theory]
    [InlineData("Creature — Bird")]
    [InlineData("Enchantment")]
    public void APermanentsParagraph_IsNotASpells(string type)
    {
        foreach (var family in Families)
            foreach (var paragraph in new[] { Removal, Return, Damage })
                family.Read(Spell(paragraph, type), paragraph).Should().BeNull();
    }

    [Theory]
    [InlineData("Choose one —\n• Destroy target creature.\n• Draw a card.", "Destroy target creature.")]
    [InlineData("Exile target creature.\nChoose one —\n• Destroy target creature.\n• Draw a card.", "Destroy target creature.")]
    public void AModeIsNotAParagraph(string text, string mode)
    {
        foreach (var family in Families)
            family.Read(Spell(text), mode).Should().BeNull();
    }
}
