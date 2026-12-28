using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RemovalChapterInAGameTests
{
    private const string DestroyCreature = "I — Destroy target creature.";

    [Theory]
    [InlineData(DestroyCreature, "Ornithopter", ZoneType.Graveyard)]
    [InlineData("I — Destroy target land.", "Forest", ZoneType.Graveyard)]
    [InlineData("I — Destroy target nonland permanent.", "Ornithopter", ZoneType.Graveyard)]
    [InlineData("I — Destroy target nonland permanent an opponent controls.", "Ornithopter", ZoneType.Graveyard)]
    [InlineData("I — Exile target artifact an opponent controls.", "Ornithopter", ZoneType.Exile)]
    [InlineData("I — Exile target nonland permanent an opponent controls.", "Ornithopter", ZoneType.Exile)]
    public async Task AProvedRemovalSlotUsesTheChosenPermanent(string line, string targetName, ZoneType destination)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, targetName);
        var target = game.Place(game.Bob, targetName);
        var bystander = game.Place(game.Bob, targetName == "Forest" ? "Grizzly Bears" : "Forest");
        game.Script(game.Alice).QueueTargets([target]);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, line);
        await CounterAbilityGame.PutPending(game, game.Alice);

        var candidates = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates;
        candidates.Should().Contain(target).And.NotContain(bystander);
        candidates.Contains(own).Should().Be(!line.Contains("an opponent controls", StringComparison.Ordinal));
        target.Zone.Should().Be(ZoneType.Battlefield);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();

        target.Zone.Should().Be(destination);
        own.Zone.Should().Be(ZoneType.Battlefield);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.3d, 715.4: a final chapter with no legal target counts and the Saga is sacrificed once.
    [Fact]
    public async Task NoLegalTargetLeavesNoChapterOnTheStack()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var saga = await ChapterSagaGame.Enter(game, game.Alice, DestroyCreature);
        await CounterAbilityGame.PutPending(game, game.Alice);

        ChapterSagaGame.Lore(saga).Should().Be(1);
        game.Services.Stack.Count.Should().Be(0);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Graveyard);
        sacrifices.Should().ContainSingle().Which.SacrificedCard.Should().BeSameAs(saga);
    }

    [Theory]
    [InlineData("I — Destroy up to one target creature.")]
    [InlineData("I — Destroy target tapped creature an opponent controls.")]
    [InlineData("I — Exile target creature until another enchantment leaves the battlefield.")]
    public void UnprovedTargetedRemovalStillHasNoWholeLineClaim(string line)
    {
        var card = ChapterSagaGame.Row(line);
        new ChapterLineFamily().Read(card, PrintedLines.Of(card)[^1]).Should().BeNull();
    }

    [Fact]
    public async Task AFinalChapterHoldsTheCreatureUntilTheSagaLeaves()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, "I — Exile target creature until this Saga leaves the battlefield.");
        await game.ResolveAsync();
        moves.Where(move => ReferenceEquals(move.Card, target)).Select(move => move.ToZone)
            .Should().Equal(ZoneType.Exile, ZoneType.Battlefield);
        saga.Zone.Should().Be(ZoneType.Graveyard);
    }
}
