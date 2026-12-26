using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TargetingGuards;

public sealed class TriggeringPlayerTargetTests
{
    [Theory]
    [InlineData("Karn, Scion of Urza", true)]
    [InlineData("Sol Ring", false)]
    public void TypeLossExcludesThePermanentFromBothOffersAndResolution(string name, bool walker)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Bob, name);
        var spec = walker ? TargetSpec.PlaneswalkerThatPlayerControls : TargetSpec.ArtifactThatOpponentControls;
        var chooser = new TargetChooser(game.Alice) { ThatPlayer = game.Bob };
        var context = game.Context(game.Alice);
        TargetEvaluator.Candidates(spec, context, chooser).Should().Equal(card);
        var held = HeldTarget.Take(card);

        // CR 613.1d, 608.2b. The same permanent is now just an Elk.
        game.Services.Effects.Register(new DefinedEffect(
            ContinuousEffectDef.Of(Selector.Source, new LayerPart.Type(TypeChange.SetCreatureForm(CardSubtype.Elk))),
            Layer.Type, card));
        CurrentCharacteristics.HasType(card, CardType.Creature).Should().BeTrue();
        TargetEvaluator.Candidates(spec, context, chooser).Should().BeEmpty();
        TargetEvaluator.StillLegal(spec, held, context, chooser).Should().BeFalse();
    }

    [Fact]
    public void ATransformedPlaneswalkerIsEligible()
    {
        using var game = new TestGame();
        var ral = (Creature)game.Place(game.Bob, "Ral, Monsoon Mage // Ral, Leyline Prodigy");
        ral.MdfcState!.Transform();
        var chooser = new TargetChooser(game.Alice) { ThatPlayer = game.Bob };
        TargetEvaluator.Candidates(TargetSpec.PlaneswalkerThatPlayerControls, game.Context(game.Alice), chooser)
            .Should().Equal(ral);
    }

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
