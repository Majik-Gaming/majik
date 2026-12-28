using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CastWithTargetsInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class CastTargetCountReadingTests
{
    [Fact]
    public async Task TheEventGameRejectsAnUnqualifiedCastTrigger()
    {
        using var game = new TestGame();
        const string instruction = "you gain 3 life";
        var wrong = TriggerProductGame.Frame("Whenever you cast a spell", instruction);
        var definition = CardDefinition.Creature("Fixture Reader", "", 3, 3).WithAbility(wrong).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var eventGame = new YourCastEventGame();
        var effectGame = new GainLifeInstructionGame();

        await Assert.ThrowsAsync<Xunit.Sdk.EqualException>(() => eventGame.Cause(game, game.Alice, source, Head,
            () => effectGame.Watch(game, game.Alice, source, instruction)));
        // The untargeted cast made it trigger too.
        Assert.Equal(3, game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().Count(firing => firing.Source == source));
    }

    [Fact]
    public void ThePrintedLineRoundTripsAndWritesTheTypedCount()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Bibliophile)!;
        var printed = Assert.Single(PrintedLines.Of(card), line => line.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, printed)!;
        var frame = TriggeredLineFamily.Frame(reading)!;
        Assert.Equal(printed.RecordText, Grammar.Engine.Start(card).Render(NodeKind.Ability, frame));
        var cast = Assert.IsType<TriggerDef.SpellCast>(frame.When);
        Assert.Equal(TriggerPlayer.You, cast.Who);
        Assert.IsType<TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount>(cast.TargetsAtCast);
        Assert.IsType<QuantityDef.TriggeringCastTargetCount>(Assert.IsType<EffectDef.Draw>(frame.Effect).Count);
        var source = TriggeredLineFamily.SourceOf(frame, new DefinitionSourceWriter(Bibliophile))!;
        Assert.Contains("TriggerPlayer.You, null, null, new TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount()", source);
        Assert.Contains("new EffectDef.Draw(new QuantityDef.TriggeringCastTargetCount())", source);
    }

    [Theory]
    [InlineData("Whenever you cast a spell")]
    [InlineData("Whenever you cast a spell with a single target")]
    [InlineData("Whenever you cast a spell that targets a creature")]
    [InlineData("Whenever you cast or copy a spell with one or more targets")]
    [InlineData("Whenever you cast your second spell with one or more targets each turn")]
    public void AnUnprovedHeadDoesNotSupplyTheCount(string head) =>
        Assert.Null(TriggerProductGame.TryFrame(head, Draw));

    [Fact]
    public void DamageAndTargetCountCannotSupplyEachOthersInstructions()
    {
        var cast = TriggerProductGame.Frame(Head, Draw);
        var hit = TriggerProductGame.Frame("Whenever this creature deals combat damage to a player", Draw);
        var renderer = Grammar.Engine.Start(TriggeredLineFamily.Host("this creature"));
        foreach (var (when, effect) in new[] { (cast.When, hit.Effect), (hit.When, cast.Effect) })
        {
            var mismatch = new TriggeredAbilityDef(when, effect);
            Assert.Null(TriggeredLineFamily.ProofOf(mismatch));
            Assert.Null(TriggeredLineFamily.SourceOf(mismatch, new DefinitionSourceWriter(Bibliophile)));
            Assert.Throws<InvalidOperationException>(() => renderer.Render(NodeKind.Ability, mismatch));
        }
        Assert.Null(TriggerProductGame.TryFrame(Head, "create that many Treasure tokens"));
        Assert.Null(TriggerProductGame.TryFrame(Head, CastManaValueBouncePartition.Instruction));
        Assert.Throws<ArgumentException>(() => new TriggeredAbilityDef(cast.When, cast.Effect,
            Seq.Of(TargetSpec.OpposingNonlandPermanentWithinCastManaValue)));
        var mixed = new EffectDef.Sequence(Seq.Of(cast.Effect, new EffectDef.Draw(new QuantityDef.TriggeringSpellManaValue())));
        Assert.Throws<ArgumentException>(() => new TriggeredAbilityDef(cast.When, mixed));
    }

    [Fact]
    public async Task TheLineProofDetectsALostCountOperand()
    {
        using var scene = new Scene();
        var frame = TriggerProductGame.Frame(Head, Draw);
        var words = TriggeredWords.Of($"{Head}, {Draw}.");
        var wrong = new TriggeredAbilityDef(frame.When, new EffectDef.Draw(QuantityDef.Of(2)));
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => TriggeredLineProof.Play(scene.Game, words, wrong));
    }
}
