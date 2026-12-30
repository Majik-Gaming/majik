using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class KarnLoyaltyInAGameTests
{
    internal const string Karn = "Karn, the Great Creator";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Karn, 1)]
    [Validates(Karn, 2)]
    public async Task AnOpponentsEquipmentAnimatesAndDetaches_AndTheManaLockFollowsKarn(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        var equipment = (Permanent)game.Place(game.Bob, "Bonesplitter");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) equipment.AttachTo(bear);
        game.SetTurn(game.Alice);

        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(
            ring, ring.EffectiveAbilities.OfType<IManaAbility>().Single()))).Should().BeFalse();
        game.Script(game.Alice).QueueTargets([equipment]);
        (await Activate(game, walker, 1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(6);
        equipment.IsEffectivelyCreature().Should().BeFalse();
        await game.ResolveAsync();

        equipment.IsEffectivelyCreature().Should().BeTrue();
        CurrentCharacteristics.HasType(equipment, CardType.Artifact).Should().BeTrue();
        (equipment.GetEffectivePower(), equipment.GetEffectiveToughness()).Should().Be((1, 1));
        equipment.AttachedTo.Should().BeNull();
        using (game.Game.EnterScope())
        {
            Majik.Core.Rules.ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(
                new ActivatedAbility(equipment, game.Bob)).Should().BeTrue();
        }
        game.Leave(walker, ZoneType.Exile);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(
            ring, ring.EffectiveAbilities.OfType<IManaAbility>().Single()))).Should().BeTrue();
        await game.RunTurnAsync(game.Bob, 2);
        equipment.IsEffectivelyCreature().Should().BeTrue();
        await game.RunTurnAsync(game.Alice, 3);
        equipment.IsEffectivelyCreature().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Karn, 2)]
    public async Task NoTargetIsLegalAndZeroManaValueMakesAZeroToughnessCreature(bool pick)
    {
        using var game = NewGame(2);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var target = game.Place(game.Bob, "Tormod's Crypt");
        game.Place(game.Bob, "Ornithopter");
        game.Place(game.Bob, "Forest");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).OtherTargets = request =>
        {
            request.LegalCandidates.Should().ContainSingle().Which.Should().BeSameAs(target);
            return pick ? [target] : [];
        };

        (await Activate(game, walker, 1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(6);
        await game.ResolveAsync();
        target.Zone.Should().Be(pick ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, ZoneType.Sideboard)]
    [InlineData(4, ZoneType.Exile)]
    [Validates(Karn, 3)]
    public async Task WishChoosesOnlyAnOwnedArtifactAndRevealsTheOutsideCard(int seats, ZoneType from)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var chosen = game.Place(game.Alice, "Sol Ring", from);
        game.Place(game.Alice, "Forest", from);
        game.Place(game.Bob, "Sol Ring", ZoneType.Exile);
        var hidden = (Card)game.Place(game.Alice, "Mind Stone", ZoneType.Exile);
        hidden.MarkExiledFaceDown([]);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueFromPile(candidates => candidates.Should().ContainSingle().Which);
        game.SetTurn(game.Alice);

        (await Activate(game, walker, -2)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(3);
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Hand);
        reveals.Should().HaveCount(from == ZoneType.Sideboard ? 1 : 0);
    }

    [Fact]
    [Validates(Karn, 3)]
    public async Task WithNoArtifactTheWishLeavesTheHandAlone()
    {
        using var game = NewGame(2);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        game.Place(game.Alice, "Forest", ZoneType.Sideboard);
        game.SetTurn(game.Alice);

        (await Activate(game, walker, -2)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();
        walker.GetEffectiveLoyalty().Should().Be(3);
    }

    [Fact]
    [Validates(Karn, 3)]
    public async Task AStolenKarnWishesWithItsControllersCards()
    {
        using var game = NewGame(2);
        var walker = (Permanent)await game.EnterAsync(game.Bob, Karn);
        var yours = game.Place(game.Alice, "Sol Ring", ZoneType.Sideboard);
        var owners = game.Place(game.Bob, "Mind Stone", ZoneType.Sideboard);
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(walker, game.Alice));
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(candidates => candidates.Should().ContainSingle().Which);

        (await Activate(game, walker, -2)).Should().BeTrue();
        await game.ResolveAsync();
        yours.Zone.Should().Be(ZoneType.Hand);
        owners.Zone.Should().Be(ZoneType.Sideboard);
    }

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        return new(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Task<bool> Activate(TestGame game, Permanent walker, int price) =>
        game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == price), []));
}
