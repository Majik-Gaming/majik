using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

public sealed class ConvokeAnnouncementTests
{
    private static Creature Spell(TestGame game, string price, params string[] otherKeywords)
    {
        var spell = new Creature("Test Convoker", price, 3, 3);
        spell.ChangeOwner(game.Alice);
        foreach (var keyword in otherKeywords.Prepend("Convoke"))
            spell.AddAbility(new KeywordAbility(keyword, spell, game.Alice));
        return game.Place(game.Alice, spell, ZoneType.Hand);
    }

    private static bool Offered(TestGame game, Card spell) =>
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null) is null;

    [Theory]
    [InlineData("{W/P}", false)]
    [InlineData("{2/W}", true)]
    public async Task OfferAndCast_PriceTheAnnouncementBeforeModifiers(string price, bool payable)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, price);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (payable)
        {
            // Two generic plus one, less two, leaves one to convoke.
            game.Place(game.Bob, "Sphere of Resistance");
            game.Place(game.Alice, "Heartless Summoning");
            game.Script(game.Alice).QueueChoice(o => o);
        }
        else
        {
            // Two life still leaves three mana. One tap and one mana fall short.
            game.Place(game.Bob, "Trinisphere");
            game.AddMana(game.Alice, "{C}");
        }

        var offered = Offered(game, spell);
        (await game.CastAsync(game.Alice, spell)).Should().Be(payable);
        offered.Should().Be(payable);
        bear.IsTapped.Should().Be(payable);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Hybrid_UsesCurrentColourOfASummoningSickCreature()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{W/U}");
        var bear = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        bear.HasSummoningSickness.Should().BeTrue();
        game.Services.Effects.Register(ColorEffects.SetColors(bear, Selector.Source, [ManaColor.Blue]));
        game.Script(game.Alice).QueueChoice(o => o);

        Offered(game, spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        bear.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Payment_RechecksColourAndControlAgainstTheLockedRemainder(bool stolen)
    {
        using var game = new TestGame();
        var spell = Spell(game, "{W}{G}");
        var wolf = (Permanent)game.Place(game.Alice, "Watchwolf");
        var total = TotalCost.ForCast(spell, game.Alice, game.Players)
            .PaidWith([new ConvokeAdditionalCost(spell, [wolf])]);
        game.AddMana(game.Alice, "{G}");
        var payer = PaymentContext.For(game.Alice);
        var plan = Payment.Propose(total, payer)!;
        Payment.Validate(total, plan, payer).IsValid.Should().BeTrue();

        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(wolf, game.Bob));
        else game.Services.Effects.Register(ColorEffects.SetColors(wolf, Selector.Source, [ManaColor.Green]));
        Payment.Validate(total, plan, payer).IsValid.Should().BeFalse();
        wolf.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    [Fact]
    public async Task PreselectedCreature_MustPayOneManaOfTheAnnouncedBranch()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{W/U}");
        var lion = (Permanent)game.Place(game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{U}");
        IAdditionalCost[] costs = [new ConvokeAdditionalCost(spell, [lion])];

        // The blue branch would strand the named creature, so there is
        // only one announcement and no choice to queue.
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AdditionalCosts: costs)))
            .Should().BeTrue();
        lion.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Blue.Should().Be(1);
    }

    [Fact]
    public void Offer_CannotAddCreaturesToAPreselectedPayment()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{W/U}{W/U}");
        var lion = (Permanent)game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");

        Offered(game, spell).Should().BeTrue();
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects)
            .WhyNotCast(spell, null, [new ConvokeAdditionalCost(spell, [lion])]).Should().NotBeNull();
    }

    [Theory]
    [InlineData("pay {U}", 20, true)]
    [InlineData("pay 2 life", 18, false)]
    public async Task HybridPhyrexian_PaysThePartnerOrLifeOnce(string answer, int life, bool tapped)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{W/U/P}");
        var merfolk = (Permanent)game.Place(game.Alice, "Merfolk of the Pearl Trident");
        game.Script(game.Alice).QueueChoice(options => [options.Single(o => o.ToString() == answer)]);
        if (tapped) game.Script(game.Alice).QueueChoice(o => o);

        Offered(game, spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        merfolk.IsTapped.Should().Be(tapped);
        game.Alice.LifeTotal.Should().Be(life);
    }

    [Fact]
    public async Task FreeFlashback_OnlyTheTaxRemainsForConvoke()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Gather Courage", ZoneType.Graveyard);
        spell.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost);
        game.Place(game.Bob, "Sphere of Resistance");
        var lion = (Permanent)game.Place(game.Alice, "Savannah Lions");
        var flashback = new FlashbackAlternativeCost(ManaCost.Zero);
        game.Script(game.Alice).QueueTargets([lion]);
        game.Script(game.Alice).QueueChoice(o => o);

        new OfferDryRun(game.Context(game.Alice), game.Services.Effects)
            .WhyNotCast(spell, flashback, null).Should().BeNull();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: flashback)))
            .Should().BeTrue();
        lion.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task DelvePaysX_AndConvokePaysBothAnnouncedHalves()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{X}{B/G}{B/G}", "Delve");
        var bears = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        game.Script(game.Alice).QueueX(5);
        game.Script(game.Alice).QueueChoice(o => o);
        game.Script(game.Alice).QueueChoice(o => o);

        Offered(game, spell).Should().BeTrue();
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(5);
        bears.Should().OnlyContain(bear => bear.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImproviseAndConvoke_NeedDistinctTaps(bool spare)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = Spell(game, "{2/W}", "Improvise");
        var artifact = (Permanent)game.Place(game.Alice, "Memnite");
        if (spare)
        {
            game.Place(game.Alice, "Grizzly Bears");
            game.Script(game.Alice).QueueChoice(o => o);
            game.Script(game.Alice).QueueChoice(o => o);
        }

        Offered(game, spell).Should().Be(spare);
        (await game.CastAsync(game.Alice, spell)).Should().Be(spare);
        artifact.IsTapped.Should().Be(spare);
    }
}
