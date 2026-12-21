using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ParapetThrasherThreeSeatTests
{
    private const string Name = "Parapet Thrasher";

    [Fact]
    [ThreeSeatProof(Name, 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof(Name, 2, OpponentWordings.AnOpponent, 1, 2)]
    public async Task ThirdSeatCombatDamageNamesItsArtifactAndExcludesItFromTheDamageMode()
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new());
        var source = (Permanent)game.Place(game.Alice, Name);
        var second = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var hitArtifact = game.Place(game.Carol, "Sol Ring");
        var otherArtifact = game.Place(game.Bob, "Sol Ring");
        var script = game.Script(game.Alice);
        script.QueueMode(0);
        script.QueueTargets([hitArtifact]);
        script.QueueAttackers(new CombatPlan([new(source, game.Carol), new(second, game.Carol)]));
        script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            firing.TriggeringPlayer.Should().BeSameAs(game.Carol);
            firing.TriggeringAmount.Should().Be(9);
            return PriorityAction.Pass;
        });
        source.ClearSummoningSickness();
        second.ClearSummoningSickness();
        await game.RunTurnAsync(game.Alice);
        hitArtifact.Zone.Should().Be(ZoneType.Graveyard);
        otherArtifact.Zone.Should().Be(ZoneType.Battlefield);
        game.Carol.LifeTotal.Should().Be(11);

        script.QueueMode(1);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Carol, 1, source, combat: true);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(16);
        game.Carol.LifeTotal.Should().Be(10);
        game.Alice.LifeTotal.Should().Be(20);
    }
}
