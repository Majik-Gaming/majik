using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Moq;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class TheStoneBrainTests
{
    private readonly Player _alice = new("Alice", 20);
    // #4614 — the resolution waits for the name. It was an async lambda given to
    // an Action, so the ability finished while the controller was still asked.
    [Fact]
    public async Task TheStoneBrain_IsStillResolving_UntilTheNameIsChosen()
    {
        using var game = new TestGame();
        var brain = game.Place(game.Alice, "The Stone Brain", ZoneType.Battlefield);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        var answer = new TaskCompletionSource<string>();
        var seat = new Mock<IPlayerAgent>();
        seat.Setup(a => a.ChooseCardNameAsync(
                It.IsAny<GameContext?>(), It.IsAny<CardNameRequest>(), It.IsAny<CancellationToken>()))
            .Returns(answer.Task);
        seat.Setup(a => a.ChooseLibraryPickAsync(It.IsAny<GameContext?>(), It.IsAny<IReadOnlyList<ICard>>(),
                It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GameContext? _, IReadOnlyList<ICard> cards, string _, bool _, CancellationToken _) => cards[0]);
        var ctx = new ResolutionContext(
            game.Alice, seat.Object, null, new IReadOnlyList<object>[] { new object[] { game.Bob } });

        var resolution = brain.Abilities.OfType<ActivatedAbility>().Single().Effects.Single()
            .ExecuteAsync(ctx).AsTask();

        resolution.IsCompleted.Should().BeFalse("the name is chosen as it resolves (CR 608.2d)");
        answer.SetResult("Lightning Bolt");
        await resolution;
        bolt.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public void TheStoneBrain_IsLegendaryArtifact_WithTwoManaCost()
    {
        var brain = NamedCardFactory.Create("The Stone Brain", _alice)!;

        brain.HasType(CardType.Artifact).Should().BeTrue();
        brain.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        brain.Name.Should().Be("The Stone Brain");
        brain.ManaCost.Should().Be("{2}");
        brain.Owner.Should().BeSameAs(_alice);
        brain.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_TheStoneBrain()
    {
        var card = NamedCardFactory.Create("The Stone Brain", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("The Stone Brain");
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    [Fact]
    public void TheStoneBrain_HasSingleActivatedAbility_NoManaAbilities()
    {
        var brain = NamedCardFactory.Create("The Stone Brain", _alice)!;

        brain.Abilities.OfType<ManaAbility>().Should().BeEmpty();
        brain.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void Ability_IsSorcerySpeed_HasManaAndTapCosts()
    {
        var brain = NamedCardFactory.Create("The Stone Brain", _alice)!;
        var ab = brain.Abilities.OfType<ActivatedAbility>().Single();

        ab.IsSorcerySpeed.Should().BeTrue(
            "the printed cost ends with \"Activate only as a sorcery\" (CR 117.1a / 307.5)");
        ab.Costs.OfType<ManaCostCost>().Should().ContainSingle(
            "the printed cost includes a {2} mana pip");
        ab.Costs.OfType<AdditionalCost>().Should().ContainSingle(
            c => c.CostType == AdditionalCostType.Tap,
            "the ability costs {T}");
    }
}
