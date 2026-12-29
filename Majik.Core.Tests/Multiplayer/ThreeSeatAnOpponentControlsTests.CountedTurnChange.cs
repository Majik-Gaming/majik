using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public partial class ThreeSeatAnOpponentControlsTests
{
    [Theory]
    [ThreeSeatCase("Blight-Breath Catoblepas", 1, An, 2, 2)]
    [ThreeSeatCase("Chupacabra Echo", 1, An, 2, 2)]
    [ThreeSeatCase("Cloud of Darkness", 2, An, 2, 2)]
    [ThreeSeatCase("Drana's Silencer", 1, An, 1, 1)]
    [ThreeSeatCase("Threnody Singer", 3, An, 1, 0)]
    public async Task WhenItEnters_TheCountedShrinkCanAffectEitherOpponent(string card, int power, int toughness)
    {
        var each = GiveEach("Craw Wurm");
        _game.Place(Alice, "Forest", ZoneType.Graveyard);
        _game.Place(Alice, "Grizzly Bears", ZoneType.Graveyard);
        _game.Script(Alice).QueueTargets([each[Carol]]);
        _game.Enter(Alice, card);
        await _game.ResolveAsync();

        OnlyTheOpponentsPermanentsWereOffered(each);
        foreach (var (seat, creature) in each)
        {
            var target = (Permanent)creature;
            (target.GetEffectivePower(), target.GetEffectiveToughness())
                .Should().Be(seat == Carol ? (6 - power, 4 - toughness) : (6, 4));
        }
    }

    [Fact]
    [ThreeSeatProof("Escaped Experiment", 1, An)]
    public async Task TheCountedPowerLossCanAffectAnOpponentWhoWasNotAttacked()
    {
        var each = GiveEach("Craw Wurm");
        var source = (Permanent)_game.Place(Alice, "Escaped Experiment");
        source.ClearSummoningSickness();
        _game.Place(Alice, "Ornithopter");
        _game.Place(Alice, "Island", ZoneType.Library);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, Bob)]));
        _game.Script(Alice).QueueTargets([each[Carol]]);
        (int Power, int Toughness)? atBlocks = null;
        _game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareBlockers && each[Carol] is Permanent target)
                atBlocks = (target.GetEffectivePower(), target.GetEffectiveToughness());
        });
        await _game.RunTurnAsync(Alice);

        OnlyTheOpponentsPermanentsWereOffered(each);
        atBlocks.Should().Be((4, 4));
    }
}
