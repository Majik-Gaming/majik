using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TargetingGuards;

public sealed class TriggeringPlayerTargetTests
{
    [Fact]
    public void EachFiringOffersOnlyTheDamagedPlayersArtifacts()
    {
        using var game = new TestGame(carol: new());
        var bob = game.Place(game.Bob, "Sol Ring");
        var carol = game.Place(game.Carol, "Sol Ring");
        game.Place(game.Alice, "Sol Ring");
        game.Place(game.Carol, "Grizzly Bears");
        var spec = TargetSpec.ArtifactThatOpponentControls;
        var context = game.Context(game.Alice);
        var chooser = new TargetChooser(game.Alice);
        var first = chooser with { ThatPlayer = game.Bob };
        var second = chooser with { ThatPlayer = game.Carol };

        TargetEvaluator.HasEnough(spec, context, chooser).Should().BeFalse();
        TargetEvaluator.Candidates(spec, context, first).Should().Equal(bob);
        TargetEvaluator.Candidates(spec, context, second).Should().Equal(carol);
        TargetEvaluator.Candidates(spec, context, first with { Controller = game.Carol }).Should().Equal(bob);

        var held = HeldTarget.Take(carol);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)carol, game.Bob));
        TargetEvaluator.StillLegal(spec, held, context, second).Should().BeFalse();
        TargetEvaluator.HasEnough(spec, context, second).Should().BeFalse();
        TargetEvaluator.Candidates(spec, context, first).Should().BeEquivalentTo([bob, carol]);
    }

    [Fact]
    public void ADepartedPlayerDoesNotFallBackToAnotherOpponent()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var ring = game.Place(game.Bob, "Sol Ring");
        game.Place(game.Carol, "Sol Ring");
        var spec = TargetSpec.ArtifactThatOpponentControls;
        var chooser = new TargetChooser(game.Alice) { ThatPlayer = game.Bob };
        var held = HeldTarget.Take(ring);
        TargetEvaluator.HasEnough(spec, game.Context(game.Alice), chooser).Should().BeTrue();

        game.Game.Leave(game.Bob, Majik.Core.Game.LeaveReason.Conceded);

        TargetEvaluator.HasEnough(spec, game.Context(game.Alice), chooser).Should().BeFalse();
        TargetEvaluator.StillLegal(spec, held, game.Context(game.Alice), chooser).Should().BeFalse();
    }

    [Fact]
    public async Task TheTargetMustStillBeTargetableAndTheSameObject()
    {
        using var game = new TestGame(carol: new());
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        var spec = TargetSpec.ArtifactThatOpponentControls;
        var context = game.Context(game.Alice);
        var chooser = new TargetChooser(game.Alice) { ThatPlayer = game.Bob };
        var held = HeldTarget.Take(ring);
        TargetEvaluator.StillLegal(spec, held, context, chooser).Should().BeTrue();
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(ring, "Hexproof"));
        TargetEvaluator.StillLegal(spec, held, context, chooser).Should().BeFalse();
        TargetEvaluator.HasEnough(spec, context, chooser).Should().BeFalse();
        game.Leave(ring, ZoneType.Exile);
        await game.EnterAsync(game.Bob, ring);
        TargetEvaluator.HasEnough(spec, context, chooser).Should().BeTrue();
        TargetEvaluator.StillLegal(spec, held, context, chooser).Should().BeFalse();
    }
}
