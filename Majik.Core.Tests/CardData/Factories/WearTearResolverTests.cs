using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public sealed class WearTearResolverTests
{
    [Theory]
    [InlineData(SplitCardCast.Half.Left, "Wear", "{1}{R}", ManaColor.Red, "artifact")]
    [InlineData(SplitCardCast.Half.Right, "Tear", "{W}", ManaColor.White, "enchantment")]
    public void EachHalfHasItsOwnCharacteristicsAndResolverContract(
        SplitCardCast.Half half, string name, string cost, ManaColor color, string target)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        var pair = SplitCards.For(card)!;
        var face = pair[half];
        face.Name.Should().Be(name);
        face.ManaCost.Should().Be(cost);
        face.Type.Should().Be(CardType.Instant);
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);

        var context = game.Context(game.Alice);
        var definition = context.SpellDefinitions!(SplitCards.HalfReference(card, half), game.Alice);
        definition.Should().NotBeNull();
        definition!.HasVariableX.Should().BeFalse();
        definition.Modes.Should().BeEmpty();
        var request = definition.TargetRequests.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((1, 1));
        request.Description.Should().Contain(target);

        using var announced = card.ReadAsFace(half == SplitCardCast.Half.Left ? face.Face : pair.RightFace);
        CardColors.GetColors(card).Should().ContainSingle().Which.Should().Be(color);
    }

    [Theory]
    [InlineData("one marker")]
    [InlineData("duplicate marker")]
    [InlineData("metadata mismatch")]
    [InlineData("aftermath")]
    [InlineData("unread half")]
    public void GenerationRequiresOneCompleteFusedPair(string defect)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Wear // Tear")!;
        var rightText = defect switch
        {
            "one marker" => "Destroy target enchantment.",
            "duplicate marker" => "Destroy target enchantment.\nFuse\nFuse",
            "unread half" => "Target enchantment does something else.\nFuse",
            _ => row.Faces[1].OracleText,
        };
        var copy = new CardEntity
        {
            Name = row.Name,
            Layout = row.Layout,
            TypeLine = row.TypeLine,
            ManaCost = row.ManaCost,
            Faces = [row.Faces[0], row.Faces[1] with { OracleText = rightText }],
            ScryfallKeywords = defect switch
            {
                "metadata mismatch" => [],
                "aftermath" => ["Fuse", "Aftermath"],
                _ => ["Fuse"],
            },
        };

        DefinitionGenerator.GenerateReplacing(copy).Card.Should().BeNull();
    }

    [Fact]
    public void FusedResolverHasOneIndependentRequestForEachHalf()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        var fuse = new SplitCardCastCost(SplitCards.For(card)!, fused: true);
        var cast = fuse.Definition(card, game.Alice, game.Context(game.Alice));
        cast.Should().NotBeNull();
        cast!.TargetRequests.Select(request => request.ModeIndex).Should().Equal(0, 1);
        cast.TargetRequests.Select(request => request.Description).Should().Equal("target artifact", "target enchantment");
        fuse.AlternativeManaCost.Should().Be(ManaCost.Parse("{1}{R}{W}"));
    }
}
