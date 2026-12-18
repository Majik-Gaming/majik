using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5890 — a copy of a game, what the bot's search plays, has the exile-play permissions of the game with their
/// ends (CR 611.3a, 513.1, 514.2): the land is played from exile there, the permission ends at its End step there,
/// and the game copied is not changed by either. Three seats.
/// </summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class ExilePlayInACopyInAGameTests
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;

    /// <summary>Alice's Inti answers a discard with the top card of her library, Forest, to play until her next
    /// end step.</summary>
    private async Task<Card> TheForestInti_Exiled()
    {
        _game.Place(Alice, "Inti, Seneschal of the Sun");
        _game.Place(Alice, "Plains", ZoneType.Library); // Fear of Missing Out's draw
        var forest = _game.Place(Alice, "Forest", ZoneType.Library);
        _game.Place(Alice, "Plains", ZoneType.Library);
        var discarded = _game.Place(Alice, "Memnite", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueFromHand(discarded);

        await _game.EnterAsync(Alice, "Fear of Missing Out");
        await _game.ResolveAsync();

        forest.Zone.Should().Be(ZoneType.Exile);
        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(Alice);
        return forest;
    }

    [Fact]
    public async Task TheLandIsPlayedFromExileInTheCopyOnly()
    {
        var forest = await TheForestInti_Exiled();
        using var copy = new GameCopy(_game);

        (await copy.ActAsync(Alice, new PriorityAction.PlayLand(copy.Of(forest)))).Should().BeTrue();

        copy.Of(forest).Zone.Should().Be(ZoneType.Battlefield);
        forest.Zone.Should().Be(ZoneType.Exile, "the game copied is not changed");
        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(Alice);
    }

    [Fact]
    public async Task TheCopysEndStepEndsThePermissionThere_AndThroughAnotherSeatsItDoesNot()
    {
        var forest = await TheForestInti_Exiled();
        using var copy = new GameCopy(_game, active: _game.Bob);

        await copy.BeginStepAsync(StepStateType.End);
        copy.Of(forest).RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(copy.Of(Alice),
            "Bob's End step is not Alice's, and the permission is Alice's in the copy");
        copy.Of(forest).RuntimeExileCastAllowedCaster.Should().BeSameAs(copy.Of(Alice));
    }

    [Fact]
    public async Task TheCopysOwnEndStep_EndsThePermissionThere_NotInTheGameCopied()
    {
        var forest = await TheForestInti_Exiled();
        using var copy = new GameCopy(_game);

        await copy.BeginStepAsync(StepStateType.End);

        copy.Of(forest).RuntimeExileLandPlayAllowedPlayer.Should().BeNull("Alice's End step in the copy");
        copy.Of(forest).RuntimeExileCastAllowedCaster.Should().BeNull();
        forest.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(Alice, "the game copied has not had its End step");
        forest.RuntimeExileCastAllowedCaster.Should().BeSameAs(Alice);
    }

    [Fact]
    public async Task ACopyOfTheCopy_KeepsThePermissionAndItsEnd()
    {
        var forest = await TheForestInti_Exiled();
        using var copy = new GameCopy(_game);
        using var nested = copy.Fork();

        nested.Of(copy.Of(forest)).RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(nested.Of(copy.Of(Alice)));
        await nested.BeginStepAsync(StepStateType.End);

        nested.Of(copy.Of(forest)).RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
        copy.Of(forest).RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(copy.Of(Alice));
    }
}
