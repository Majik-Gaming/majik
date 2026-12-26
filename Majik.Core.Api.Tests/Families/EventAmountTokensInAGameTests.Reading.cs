using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EventAmountTokensInAGameTests
{
    private const string SelfHit = "Whenever this creature deals combat damage to a player";
    private const string Monks = "create that many 1/1 white Monk creature tokens with prowess";
    private const string Blood = "create that many Blood tokens";

    [Theory]
    [InlineData("When this creature enters", Monks)]
    [InlineData("When this creature dies", Blood)]
    [InlineData("Whenever one or more creatures you control deal combat damage to a player", Blood)]
    [InlineData(SelfHit, "create X 1/1 white Monk creature tokens with prowess")]
    [InlineData(SelfHit, "create that many 1/1 white Monk creature token with prowess")]
    [InlineData(SelfHit, "create that many tapped Treasure token")]
    [InlineData(SelfHit, "create that many Monster Role tokens")]
    [InlineData(SelfHit, "create that many 1/1 white Monk creature tokens with prowess and \"When this token dies, create a 1/1 black Rat creature token.\"")]
    [InlineData(SelfHit, "you may " + Monks)]
    [InlineData(SelfHit, "if you control a Forest, " + Monks)]
    [InlineData(SelfHit, "create that many 0/1 colorless Eldrazi Spawn creature tokens. They have \"Sacrifice this token: Add {C}.\"")]
    [InlineData(SelfHit, Blood + " for each creature you control")]
    public void WrongProducersAndUnprovedTokenInstructionsAreRefused(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    [Theory]
    [InlineData(Monks)]
    [InlineData(Blood)]
    public void EventQuantityCannotEscapeToAnUnrelatedFrameOrCachedRead(string words)
    {
        const string unrelated = "When this creature enters";
        using var cache = LineReadingCache.Enter();
        Assert.Null(TriggerProductGame.TryFrame(unrelated, words));
        var frame = TriggerProductGame.Frame(SelfHit, words);
        Assert.True(TriggerProductGame.Allowed(frame));
        Assert.Null(TriggerProductGame.TryFrame(unrelated, words));

        foreach (var instruction in new[] { frame.Effect, new EffectDef.MayPay(new CostDef.Mana("{1}"), frame.Effect) })
        {
            var invalid = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), instruction);
            Assert.Throws<InvalidOperationException>(() => Grammar.Engine.Start(null).Render(NodeKind.Ability, invalid));
            Assert.Null(TriggeredLineFamily.SourceOf(invalid, new DefinitionSourceWriter("Fixture Source")));
        }
        Assert.Null(Grammar.Engine.Start(null).Read<EffectDef>(NodeKind.Effect, new Phrase(words)));
    }

    [Fact]
    public async Task RemovingTheTokenBatchFailsThePrintedLineProof()
    {
        var frame = TriggerProductGame.Frame(SelfHit, Monks);
        var effect = Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect);
        var amended = new TriggeredAbilityDef(frame.When, effect with { Count = QuantityDef.Of(0) });
        using var scene = new Scene();
        var words = TriggeredWords.Of("Whenever ~ deals combat damage to a player, " + Monks + ".");

        await Assert.ThrowsAsync<Xunit.Sdk.EqualException>(() => TriggeredLineProof.Play(scene.Game, words, amended));
    }

    [Theory]
    [InlineData("Pollenbright Wings", true)]
    [InlineData("Scepter of Celebration", true)]
    [InlineData("Wand of Orcus", true)]
    [InlineData("Rapacious One", false)]
    public void TheInventoryReadsOnlyTheProvedTokenInstruction(string card, bool read)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var printed = Assert.Single(PrintedLines.Of(row), line => line.RecordText.Contains("create that many", StringComparison.Ordinal));
        var family = new TriggeredLineFamily();
        Assert.Equal(read, family.Read(row, printed) is { } line && family.Define(line) is not null);
    }
}
