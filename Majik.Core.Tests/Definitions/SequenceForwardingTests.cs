using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>A sequence says of itself what its steps say (CR 608.2c), with or without the printed words between them.</summary>
public sealed class SequenceForwardingTests
{
    private static readonly EffectDef Sweep =
        GroupRemovalFamily.SpellOf(EmbeddedCardRepository.Shared.GetByName("Day of Judgment")!)!.Effect;

    private static readonly EffectDef Loss = new EffectDef.LoseLife(LifeLosers.You, QuantityDef.Of(2));

    private static EffectDef[] Both(EffectDef first, EffectDef second)
    {
        var steps = Seq.Of(first, second);
        return [new EffectDef.Sequence(steps), new EffectDef.Instructions(steps) { Joins = Seq.Of(EffectDef.StepJoin.And) }];
    }

    // CR 107.3a: the X a later step reads is announced with the spell.
    [Fact]
    public void AStepThatReadsX_MakesTheSequenceReadIt()
    {
        var reads = new EffectDef.LoseLife(LifeLosers.You, QuantityDef.AnnouncedX);

        Both(Loss, reads).Should().OnlyContain(effect => effect.ReadsAnnouncedX);
        Both(Loss, Loss).Should().OnlyContain(effect => !effect.ReadsAnnouncedX);
    }

    [Fact]
    public void TheGroupAStepRemoves_IsTheSequences()
    {
        Both(Loss, Sweep).Should().OnlyContain(effect => effect.Removes == Sweep.Removes);
        Both(Loss, Loss).Should().OnlyContain(effect => effect.Removes == null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASequence_ChangesSomething_WhenAStepDoes_AndDoesNotSayWhenAStepDoesNot(bool creature)
    {
        using var game = new TestGame();
        if (creature) game.Place(game.Bob, "Grizzly Bears");
        var probe = new SpellEmptinessProbe(game.Context(game.Alice), game.Alice, null);

        Both(Sweep, Sweep).Should().OnlyContain(effect => effect.WouldChangeSpell!(probe) == creature);
        Both(Sweep, Loss).Should().OnlyContain(effect => effect.WouldChangeSpell == null);
    }
}
