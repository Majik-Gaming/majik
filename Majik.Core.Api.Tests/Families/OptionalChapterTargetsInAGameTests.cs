using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OptionalChapterTargetsInAGameTests
{
    private const string Destroy = "destroy up to one other target artifact or enchantment.";
    private const string Blink = "exile up to one other target permanent you control. Return that card to the battlefield under its owner's control at the beginning of the next end step.";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OptionalDestroyCanTargetASeparateSagaWithTheSameName(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        var text = ChapterSagaGame.Lines(("I", Destroy), ("II, III", Blink));
        var other = ChapterSagaGame.Build(text, game.Bob);
        game.Place(game.Bob, other, ZoneType.Battlefield);
        game.Script(game.Alice).QueueTargets([other]);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, text);
        await CounterAbilityGame.PutPending(game, game.Alice);

        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle();
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates
            .Should().Contain(other).And.NotContain(saga);
        await game.ResolveAsync();
        other.Zone.Should().Be(ZoneType.Graveyard);
        saga.IsPresentOnBattlefield.Should().BeTrue();
    }

    [Theory]
    [InlineData("I — Destroy up to one target artifact or enchantment.")]
    [InlineData("I — Exile up to one other target artifact or enchantment.")]
    [InlineData("I — Exile up to one other target permanent you control. Return that card to the battlefield under your control at the beginning of the next end step.")]
    [InlineData("I — For each player, exile up to one other target enchantment or creature that player controls until this Saga leaves the battlefield.")]
    public void NeighboringWordsAreStillRefused(string text)
    {
        var card = ChapterSagaGame.Row(text);
        new ChapterLineFamily().Read(card, PrintedLines.Of(card)[^1]).Should().BeNull();
    }
}
