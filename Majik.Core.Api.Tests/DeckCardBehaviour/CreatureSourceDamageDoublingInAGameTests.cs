using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CreatureSourceDamageDoublingInAGameTests
{
    private const string Doubler = "Gratuitous Violence";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Validates(Doubler, 1)]
    public async Task DoublesTheControlledCreaturesDamageTogether(bool fourSeats, bool animated)
    {
        var extraSeat = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extraSeat, dave: extraSeat);
        var enchantment = await CastAsync(game, game.Alice, Doubler, "{2}{R}{R}{R}");
        enchantment.Zone.Should().Be(ZoneType.Battlefield);

        var dealer = (Permanent)game.Place(game.Alice, animated ? "Mutavault" : "Grizzly Bears");
        if (animated)
        {
            dealer.IsEffectivelyCreature().Should().BeFalse();
            await AnimateAsync(game, dealer);
        }
        dealer.IsEffectivelyCreature().Should().BeTrue();

        var walls = game.Players.Select(player => (Permanent)game.Place(player, "Wall of Stone")).ToArray();
        var damage = game.Record<DamageDealtEvent>();
        await CastAsync(game, game.Alice, "Chandra's Ignition", "{3}{R}{R}", dealer);

        damage.Should().HaveCount(walls.Length + game.Players.Count - 1);
        damage.Should().OnlyContain(hit => hit.SourceCard == dealer && hit.Amount == 4);
        walls.Should().OnlyContain(wall => wall.MarkedDamage == 4);
        game.Players.Where(player => player != game.Alice).Should().OnlyContain(player => player.LifeTotal == 16);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [Validates(Doubler, 1)]
    public async Task AReturnedLandUsesTheExactDepartedCreaturesTypeAndController()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Doubler);
        var vault = (Permanent)game.Place(game.Alice, "Mutavault");
        await AnimateAsync(game, vault);
        var original = vault.Ref;

        await CastAsync(game, game.Bob, "Unsummon", "{U}", vault);
        vault.Zone.Should().Be(ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(vault))).Should().BeTrue();
        vault.Ref.Should().NotBe(original);
        vault.IsEffectivelyCreature().Should().BeFalse();

        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(vault, game.Bob));
        vault.Controller.Should().BeSameAs(game.Bob);
        var mountain = game.Place(game.Alice, "Mountain");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var sameBear = bear.Ref;
        game.Services.Effects.Register(TypeEffects.NotACreature(bear));
        bear.Ref.Should().Be(sameBear);
        bear.IsEffectivelyCreature().Should().BeFalse();
        var dealt = await DamageFunnel.DealTogetherAsync(
            [new(game.Bob, 2, vault, original), new(game.Carol, 2, vault), new(game.Alice, 1, mountain), new(game.Carol, 1, bear)],
            ResolutionContext.For(game.Alice, null, game.Context(), null));

        dealt.Select(hit => hit.Amount).Should().Equal(4, 2, 1, 1);
        game.Players.Select(player => player.LifeTotal).Should().Equal(19, 16, 17);
    }

    [Fact]
    [Validates(Doubler, 1)]
    public async Task AControlledAnimatedLandDealsDoubleCombatDamage()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Doubler, "Mutavault", "Wastes"]), new Seat());
        var vault = table.In(table.Alice, ZoneType.Battlefield, "Mutavault");
        var wastes = table.In(table.Alice, ZoneType.Battlefield, "Wastes");
        var animation = vault.Abilities.OfType<ActivatedAbility>().Single();
        table.Attack.Add(vault.InstanceId);
        table.ManaAnswer = _ => new ChooseManaCommand([wastes.InstanceId]);
        var activated = false;

        await table.RunAsync(_ =>
        {
            if (activated || table.Facade.CurrentPhase != StepStateType.BeginningOfCombat) return null;
            activated = true;
            return new ActivateAbilityCommand(vault.InstanceId, animation.Id);
        }, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(16);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheProductionGateAdmitsTheCard(int seats) =>
        CardPlayability.RefusedIn([Doubler], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static async Task AnimateAsync(TestGame game, Permanent vault)
    {
        var animation = vault.Abilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility);
        game.AddMana(game.Alice, "{1}");
        (await game.ActivateAsync(game.Alice, animation)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task<ICard> CastAsync(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, card, targets)).Should().BeTrue();
        await game.ResolveAsync();
        return card;
    }
}
