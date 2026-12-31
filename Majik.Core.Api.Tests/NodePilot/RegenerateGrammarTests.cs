using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>#5906 — the node family "Regenerate [subject]" reads every subject the filter families read, and renders what it
/// read (line-shape proof design 6.2).</summary>
[OwnCardRows("Checks both a card name and its shortened name in the grammar, including spellings outside the printed line.")]
[Trait("NotAGuard", "reads and renders lines of one node family; the family guards check the family")]
public sealed class RegenerateGrammarTests
{
    private static CardEntity Card(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    [Theory]
    [InlineData("Drudge Skeletons", "Regenerate this creature")]
    [InlineData("Ink-Eyes, Servant of Oni", "Regenerate Ink-Eyes, Servant of Oni")]
    [InlineData("Ink-Eyes, Servant of Oni", "Regenerate Ink-Eyes")]
    [InlineData("Asceticism", "Regenerate target creature")]
    [InlineData("Regeneration", "Regenerate enchanted creature")]
    public void TheEffect_IsReadAndRenderedBack(string card, string phrase)
    {
        var session = Grammar.Engine.Start(Card(card));

        var node = session.Read<EffectDef>(NodeKind.Effect, new Phrase(phrase, Card(card)));

        node.Should().BeOfType<EffectDef.Regenerate>();
        session.Render(NodeKind.Effect, node!).Should().Be(phrase);
    }

    [Fact]
    public void RegeneratingATarget_ThroughTheActivatedFrame_DeclaresOneTarget()
    {
        const string line = "{1}{G}: Regenerate target creature.";

        var ability = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, Card("Asceticism"), out var session);

        ability.Should().NotBeNull();
        ability!.Targets.Should().ContainSingle();
        session.Render(NodeKind.Ability, ability).Should().Be(line);
    }

    [Fact]
    public void RegenerateWithNoSubject_IsNotRead()
    {
        Grammar.Engine.Start(Card("Drudge Skeletons"))
            .Read<EffectDef>(NodeKind.Effect, new Phrase("Regenerate", Card("Drudge Skeletons"))).Should().BeNull();
    }
}
