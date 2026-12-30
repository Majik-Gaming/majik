using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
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

    [Fact]
    public async Task TheVehiclesAnimationExpiresWhenItsDepartedControllersTurnWouldStart()
    {
        using var game = NewGame(4);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var vehicle = (Permanent)game.Place(game.Bob, "Smuggler's Copter");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([vehicle]);

        (await Activate(game, walker, 1)).Should().BeTrue();
        await game.ResolveAsync();
        vehicle.HasSubtype(CardSubtype.Vehicle).Should().BeTrue();
        (vehicle.GetEffectivePower(), vehicle.GetEffectiveToughness()).Should().Be((2, 2));

        game.Game.Leave(game.Alice, Majik.Core.Game.LeaveReason.Conceded);
        var duringTurns = new List<bool>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(_ => duringTurns.Add(vehicle.IsEffectivelyCreature()));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5);
        duringTurns.Should().Equal(true, true, true, false);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetThatLeftBeforeResolutionReturnsUnanimated(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var target = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([target]);

        (await Activate(game, walker, 1)).Should().BeTrue();
        game.Leave(target, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(target, ZoneType.Graveyard, ZoneType.Battlefield,
                ResolutionContext.For(game.Bob, null, null, chosenTargets: null), game.Bob);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        target.IsEffectivelyCreature().Should().BeFalse();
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

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheForkCanDeclineAStackedWishThatItsParentAccepts(int seats)
    {
        using var game = NewGame(seats);
        var walker = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var ring = game.Place(game.Alice, "Sol Ring", ZoneType.Exile);
        game.SetTurn(game.Alice);
        (await Activate(game, walker, -2)).Should().BeTrue();

        var script = new ScriptedAgent { PlainAnswers = true };
        var fork = Majik.Core.Simulation.SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(79),
            seat => seat.Id == game.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
        var forkedRing = fork.State.CardMap[ring.InstanceId];
        var asked = false;
        script.QueueFromPile(candidates =>
        {
            asked = true;
            candidates.Should().ContainSingle().Which.Should().BeSameAs(forkedRing);
            return null;
        });
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        asked.Should().BeTrue();

        game.Script(game.Alice).QueueFromPile(ring);
        await game.ResolveAsync();
        ring.Zone.Should().Be(ZoneType.Hand);
        forkedRing.Zone.Should().Be(ZoneType.Exile);
    }

    private static TestGame NewGame(int seats) =>
        Table.New(deck: ["Forest", "Forest", "Forest", "Forest"], atLeast: seats);

    private static Task<bool> Activate(TestGame game, Permanent walker, int price) =>
        game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(
            walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == price), []));
}
