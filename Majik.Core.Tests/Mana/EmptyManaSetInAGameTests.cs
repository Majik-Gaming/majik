using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// CR 605.2, 106.5 — a "mana of any color (or type) that … could produce" ability whose set is
/// empty is still a mana ability: it may be activated, the permanent taps and no mana is added.
/// Nothing is "tapped for mana" (CR 106.12a), and no payment taps a source for nothing (#6520).
/// </summary>
[Trait("Color", "C")]
public sealed class EmptyManaSetInAGameTests : IDisposable
{
    private readonly TestGame _game = new();

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;

    public void Dispose() => _game.Dispose();

    private static List<IManaAbility> UsableAbilities(TestGame game, ICard card)
    {
        using var scope = game.Game.EnterScope();
        var permanent = (Permanent)card;
        return EffectiveManaAbilities
            .For(permanent, game.Services.Effects, permanent.Controller, game.Players)
            .Where(ability => ability.CanActivate())
            .ToList();
    }

    private List<IManaAbility> UsableAbilities(ICard card) => UsableAbilities(_game, card);

    private async Task<bool> TapAsync(Player player, ICard card) =>
        await _game.ActAsync(player, new PriorityAction.ActivateManaAbility(card,
            UsableAbilities(card).Should().ContainSingle().Subject));

    // ── 22: it may be activated, and nothing is tapped for mana ─────────

    [Theory]
    [InlineData("Exotic Orchard")]
    [InlineData("Fellwar Stone")]
    [InlineData("Reflecting Pool")]
    [InlineData("Naga Vitalist")]
    [InlineData("Harvester Druid")]
    [InlineData("Quirion Explorer")]
    [InlineData("Sylvok Explorer")]
    [InlineData("Star Compass")]
    [InlineData("Command Tower")]
    [InlineData("Arcane Signet")]
    public async Task AnEmptySet_TapsThePermanent_AndAddsNoMana(string name)
    {
        var card = (Permanent)_game.Place(Alice, name);
        _game.SetTurn(Alice);
        var activated = _game.Record<ManaAbilityActivatedEvent>();

        var done = await TapAsync(Alice, card);

        done.Should().BeTrue("a mana ability may be activated though it adds no mana");
        card.IsTapped.Should().BeTrue();
        Alice.ManaPool.Total.Should().Be(0);
        activated.Should().ContainSingle().Which.TappedForMana.Should().BeFalse();
        UsableAbilities(card).Should().BeEmpty("it is tapped");
    }

    // CR 106.12a — Manabarbs (a triggered ability) and Overgrowth (a triggered mana
    // ability) see a land tapped for mana. The Forest is the control: they are not mute.
    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 3, 1)]
    public async Task OnlyALandThatMadeMana_IsTappedForMana(bool opponentHasAForest, int pool, int damage)
    {
        var orchard = (Permanent)_game.Place(Alice, "Exotic Orchard");
        _game.Place(Alice, "Manabarbs");
        ((Permanent)_game.Enter(Alice, "Overgrowth")).AttachTo(orchard);
        if (opponentHasAForest) _game.Place(Bob, "Forest");
        _game.SetTurn(Alice);
        var life = Alice.LifeTotal;

        (await TapAsync(Alice, orchard)).Should().BeTrue();
        Alice.ManaPool.Total.Should().Be(pool);
        await _game.ResolveAsync();

        orchard.IsTapped.Should().BeTrue();
        (life - Alice.LifeTotal).Should().Be(damage);
    }

    [Theory]
    [InlineData("Exotic Orchard")]
    [InlineData("Reflecting Pool")]
    public void ASetThatIsNotEmpty_OffersNoTapForNothing(string name)
    {
        var card = _game.Place(Alice, name);
        _game.Place(Alice, "Island");
        _game.Place(Bob, "Forest");

        UsableAbilities(card).Should().OnlyContain(a => !a.ManaGenerated.IsZero);
    }

    [Fact]
    public void ASummoningSickCreature_CannotBeTapped_ForNothingEither()
    {
        var explorer = _game.Enter(Alice, "Quirion Explorer");

        UsableAbilities(explorer).Should().BeEmpty();
    }

    [Fact]
    public async Task ACopy_AndAGrantedLine_HaveIt()
    {
        var stone = (Permanent)_game.Place(Alice, "Fellwar Stone");
        var copy = (Permanent)_game.Place(Alice, "Ornithopter");
        using (_game.Game.EnterScope()) CopyEffects.RegisterCopy(_game.Services.Effects, copy, stone);
        var bearer = (Permanent)_game.Place(Alice, "Grizzly Bears");
        var druid = _game.Place(Alice, "Harvester Druid", ZoneType.Exile);
        using (_game.Game.EnterScope())
            foreach (var ability in GrantedActivatedAbilities.For(
                         [druid], bearer, Alice, druid, new EmbeddedCardRepository().GetByName))
                bearer.AddAbility(ability);
        _game.SetTurn(Alice);

        (await TapAsync(Alice, copy)).Should().BeTrue();
        (await TapAsync(Alice, bearer)).Should().BeTrue();

        copy.IsTapped.Should().BeTrue();
        bearer.IsTapped.Should().BeTrue();
        Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public void TheNewController_HasTheEmptySet()
    {
        var orchard = (Permanent)_game.Place(Alice, "Exotic Orchard");
        _game.Place(Bob, "Forest");
        using (_game.Game.EnterScope()) _game.Services.Effects.Register(ControlEffects.Gain(orchard, Bob));

        UsableAbilities(orchard).Should().ContainSingle().Which.ManaGenerated.IsZero.Should().BeTrue();
    }

    // ── 23: nothing taps a source for nothing ───────────────────────────

    [Theory]
    [InlineData("Exotic Orchard")]
    [InlineData("Command Tower")]
    public async Task AutoPay_TapsTheOtherSource(string name)
    {
        var orchard = (Permanent)_game.Place(Alice, name);
        var mountain = (Permanent)_game.Place(Alice, "Mountain");
        var spell = _game.Place(Alice, new Artifact("Test artifact", "{1}"), ZoneType.Hand);
        _game.SetTurn(Alice);
        // Named beside the Mountain it would be tapped for nothing: that is no payment either.
        using (_game.Game.EnterScope())
            new ManaPaymentResolver().CanProduceFor(Alice, ManaCost.Parse("{1}"), new SourceChoice([orchard, mountain]))
                .Should().BeFalse();

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();

        mountain.IsTapped.Should().BeTrue();
        orchard.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData("Exotic Orchard", "Fellwar Stone")]
    [InlineData("Command Tower", "Arcane Signet")]
    public void NoPaymentCounts_AnEmptySetSource(string land, string artifact)
    {
        var orchard = (Permanent)_game.Place(Alice, land);
        _game.Place(Alice, artifact);
        _game.SetTurn(Alice);
        using var scope = _game.Game.EnterScope();
        var cost = TotalCost.OfMana(ManaCost.Parse("{1}"), ManaSpendContext.ForAbilityCost(null));
        var context = PaymentContext.For(Alice);
        var search = new ManaPaymentResolver();

        search.TryAutoSelectSources(Alice, ManaCost.Parse("{1}"), out _).Should().BeFalse();
        search.CanProduceFor(Alice, ManaCost.Parse("{1}"), new SourceChoice([orchard])).Should().BeFalse();
        Payment.Offers(cost, context).Should().BeEmpty();
        Payment.IsPayable(cost, context).Should().BeFalse();
        new ManaAvailability(context).Potential.Should().Be(0);
        orchard.IsTapped.Should().BeFalse();
    }

    // The bot counts what each source can make before it casts: an empty set is no second mana.
    [Theory]
    [InlineData("Exotic Orchard", false)]
    [InlineData("Command Tower", false)]
    [InlineData("Forest", true)]
    public async Task ABot_DoesNotCountOnIt(string secondLand, bool casts)
    {
        _game.Place(Alice, "Forest");
        var second = (Permanent)_game.Place(Alice, secondLand);
        var bears = _game.Place(Alice, "Grizzly Bears", ZoneType.Hand);
        _game.SetTurn(Alice);

        PriorityAction action;
        using (_game.Game.EnterScope())
            action = await new HeuristicBotAgent().ChoosePriorityActionAsync(_game.Context(Alice));

        ((action as PriorityAction.CastSpell)?.Card == bears).Should().Be(casts);
        second.IsTapped.Should().BeFalse();
    }
}
