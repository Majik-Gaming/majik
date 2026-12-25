using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>"Return ... from your graveyard" (CR 400.7, 608.2b): every accepted phrase reads, prints back exactly and keeps
/// one target slot; wording the reader does not carry stays unread.</summary>
public sealed class GraveyardReturnSpellReaderTests
{
    private static (EffectDef.ReturnFromGraveyard? Effect, IReadOnlyList<TargetSpec> Targets, Grammar.Session Session) Read(string text)
    {
        var session = Grammar.Engine.Start();
        var effect = session.Read<EffectDef>(NodeKind.Effect, new Phrase(text));
        return (effect as EffectDef.ReturnFromGraveyard, session.Targets, session);
    }

    [Theory]
    [InlineData("put target artifact card from your graveyard on top of your library")]
    [InlineData("put up to three target cards from your graveyard on the bottom of your library")]
    [InlineData("return target card from your graveyard to your hand")]
    [InlineData("return target creature card from your graveyard to your hand")]
    [InlineData("return target creature card from your graveyard to the battlefield")]
    [InlineData("return target creature card from your graveyard to the battlefield tapped")]
    [InlineData("return up to two target creature cards from your graveyard to your hand")]
    [InlineData("return up to one target creature card from your graveyard to the battlefield")]
    [InlineData("return up to three target land cards from your graveyard to your hand")]
    [InlineData("return target artifact card from your graveyard to the battlefield")]
    [InlineData("return target instant or sorcery card from your graveyard to your hand")]
    [InlineData("return target artifact or enchantment card from your graveyard to your hand")]
    [InlineData("return target creature or planeswalker card with mana value 6 or less from your graveyard to the battlefield")]
    [InlineData("return target creature card with mana value 3 or less from your graveyard to the battlefield tapped")]
    [InlineData("return up to two target creature cards each with mana value 2 or less from your graveyard to the battlefield")]
    [InlineData("return target permanent card from your graveyard to your hand")]
    [InlineData("return target nonland permanent card from your graveyard to the battlefield")]
    [InlineData("return target sorcery card from your graveyard to your hand")]
    [InlineData("return target black creature card from your graveyard to your hand")]
    [InlineData("return target green card from your graveyard to your hand")]
    [InlineData("return target multicolored card from your graveyard to your hand")]
    [InlineData("return target Goblin card from your graveyard to your hand")]
    [InlineData("return up to three target Hero creature cards from your graveyard to the battlefield")]
    [InlineData("return any number of target creature cards from your graveyard to your hand")]
    public void AnAcceptedPhrase_PrintsBackExactly_WithOneSlot(string text)
    {
        var (effect, targets, session) = Read(text);

        effect.Should().NotBeNull();
        targets.Should().ContainSingle();
        session.Render(NodeKind.Effect, (EffectDef)effect!).Should().Be(text);
    }

    [Theory]
    [InlineData("put target card from your graveyard on the bottom of your library randomly")]
    [InlineData("return target creature card from a graveyard to the battlefield")]
    [InlineData("return target creature card from an opponent's graveyard to your hand")]
    [InlineData("return target creature card from your graveyard to the battlefield under your control")]
    [InlineData("return target creature card from your graveyard to the top of your library")]
    [InlineData("return target instant card from your graveyard to the battlefield")]
    [InlineData("return target card from your graveyard to the battlefield")]
    [InlineData("return target Goblin card from your graveyard to the battlefield")]
    [InlineData("return target creature card with mana value X or less from your graveyard to the battlefield")]
    [InlineData("return target creature card with mana value 3 or greater from your graveyard to the battlefield")]
    [InlineData("return up to X target creature cards from your graveyard to your hand")]
    [InlineData("return up to six target creature cards with different names from your graveyard to the battlefield")]
    [InlineData("return target creature cards from your graveyard to your hand")]
    [InlineData("return up to two target creature card from your graveyard to your hand")]
    [InlineData("return target legendary creature card from your graveyard to your hand")]
    [InlineData("return target creature card with cycling from your graveyard to your hand")]
    [InlineData("return target creature card from your graveyard to your hand. You gain 2 life")]
    public void WordingTheRecordDoesNotCarry_StaysUnread(string text) => Read(text).Effect.Should().BeNull();

    [Fact] // CR 603.10a: "another" is carried by the target's rules.
    public void AnotherTargetLeavesOutTheSource() =>
        Read("return another target creature card from your graveyard to your hand").Targets
            .Should().ContainSingle().Which.Rules.NotItsSource.Should().BeTrue();

    [Theory]
    [InlineData("library;up to three target creature cards", "new ReturnTo.LibraryTop()")]
    [InlineData("library-bottom;target card", "new ReturnTo.LibraryBottom()")]
    [InlineData("battlefield-tapped;target creature card", "new ReturnTo.Battlefield(Tapped: true)")]
    [InlineData("battlefield;up to two target creature cards", "new ReturnTo.Battlefield()")]
    [InlineData("hand;any number of target creature cards", "new ReturnTo.Hand()")]
    public void TheGeneratedDefinition_WritesTheDestinationItRead(string parameters, string destination)
    {
        var family = new GraveyardReturnSpellFamily();
        var spell = family.DefineSpell(new LineReading(GraveyardReturnSpellFamily.FamilyName, parameters))!;

        ((IAbilitySourceWriter)family).TryWriteSpell(spell, "Test Card")!.Value.Call.Should().Contain(destination);
    }
}
