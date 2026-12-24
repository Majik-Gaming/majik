using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A slice's effect words (<see cref="TriggeredEffectGame"/>): found by reflection, played in a real game, and
/// refused when two read the same words.</summary>
public sealed class TriggeredEffectGameTests
{
    private const string Trigger = "When ~ enters";

    [Fact]
    public async Task ASlicesWords_AreFound_AndItsCheckJudgesTheGame()
    {
        var words = TriggeredWords.Of($"{Trigger}, {SampleEffectGame.Words}.");
        words.Own.Should().BeOfType<SampleEffectGame>();

        using (var scene = new Scene())
            await TriggeredLineProof.Play(scene.Game, words, TriggerProductGame.Frame("When this creature enters", "draw a card"));

        using var wrong = new Scene();
        var play = () => TriggeredLineProof.Play(wrong.Game, words,
            TriggerProductGame.Frame("When this creature enters", "draw two cards"));
        await play.Should().ThrowAsync<Xunit.Sdk.XunitException>("the slice's check asserts one card");
    }

    // The games ask a slice's file only for words they do not read already: one whose words they do would never judge a
    // game, and nothing else would say so.
    [Fact]
    public void EverySlicesWords_AreAskedOfIt_ByTheGames() =>
        TriggeredEffectGame.All.Should().NotBeEmpty().And.AllSatisfy(game =>
            TriggeredWords.Of($"{game.Example.Trigger}, {game.Example.Effect}.").Own.Should().BeSameAs(game,
                $"'{game.Id}' is the reader of its own example"));

    [Fact]
    public void TwoThatReadTheSameWords_AreRefused_AndOtherWordsAreNobodys()
    {
        var twice = () => TriggeredEffectGame.Reading(Trigger, SampleEffectGame.Words, [new SampleEffectGame(), new SampleEffectGame()]);

        twice.Should().Throw<InvalidOperationException>().WithMessage("*sample and sample*");
        TriggeredEffectGame.Reading(Trigger, "the sample draws two cards").Should().BeNull();
    }
}
