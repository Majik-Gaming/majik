using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(StaticFlashbackGrantFamily.FamilyName)]
public sealed partial class StaticFlashbackGrantInAGameTests
{
    internal const string Lier = "Lier, Disciple of the Drowned";
    internal const string Return = "Return the Past";
    internal const string Tax = "Sphere of Resistance";
    internal const string Instant = "Revitalize";
    private const string Sorcery = "Divination";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() =>
        FamilyRegistry.Reader<StaticFlashbackGrantFamily>().Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayTogether(name, 2));

    [Theory]
    [InlineData(Lier, 2)]
    [InlineData(Lier, 4)]
    [InlineData(Return, 2)]
    [InlineData(Return, 4)]
    [SecondEffectCase]
    public Task WholeCardWithAnotherEffectInPlay(string name, int seats) => PlayTogether(name, seats);

    private static async Task PlayTogether(string name, int seats)
    {
        using var game = Table.New(Variant.Plain, ["Island", "Island", "Island"], atLeast: seats);
        var you = game.Alice;
        var instant = game.Place(you, Instant, ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, Instant, ZoneType.Graveyard);
        var creature = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, Tax);
        game.AddMana(you, "{1}{W}");
        game.AddMana(game.Bob, "{2}{W}");
        Assert.Empty(Offers(game, you, instant));

        var source = game.Enter(you, name);
        Assert.Empty(Offers(game, you, instant)); // The flashback alone is one mana short after the tax.
        game.AddMana(you, "{1}");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, instant))));
        Assert.Equal(name != Lier, CounterRules.CanBeCountered(game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, instant.Zone);
        Assert.Equal(23, you.LifeTotal);
        Assert.True(you.ManaPool.IsEmpty);

        var sorcery = game.Place(you, Sorcery, ZoneType.Library);
        game.Services.Zones.MoveCard(sorcery, ZoneType.Library, ZoneType.Graveyard);
        game.AddMana(you, "{3}{U}");
        Assert.Empty(Offers(game, you, creature));
        Assert.Empty(Offers(game, game.Bob, theirs));
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, sorcery))));
        Assert.True(you.ManaPool.IsEmpty);

        game.Leave(source, ZoneType.Graveyard);
        Assert.True(CounterRules.CanBeCountered(game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, sorcery.Zone);
        Assert.Equal(3, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(Lier, false)]
    [InlineData(Return, true)]
    [SecondEffectCase]
    public async Task TheNewControllerGetsTheGrantAtThePrintedTime(string name, bool duringOwnTurn)
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var other = game.Carol;
        var source = (Permanent)game.Enter(you, name);
        var ours = game.Place(you, Instant, ZoneType.Graveyard);
        var theirs = game.Place(other, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        game.AddMana(other, "{1}{W}");
        var oldOffer = Assert.Single(Offers(game, you, ours));

        var theft = ControlEffects.Gain(source, other);
        game.Services.Effects.Register(theft);
        Assert.Same(other, source.Controller);
        Assert.Empty(Offers(game, you, ours));
        Assert.False(await game.ActAsync(you, oldOffer));
        Assert.Equal(duringOwnTurn ? 0 : 1, Offers(game, other, theirs).Count());

        game.SetTurn(other);
        Assert.Single(Offers(game, other, theirs));
        game.Services.Effects.Unregister(theft);
        Assert.Empty(Offers(game, other, theirs));
        Assert.Equal(duringOwnTurn ? 0 : 1, Offers(game, you, ours).Count());
    }

    [Fact]
    public async Task LosingOneOfLiersAbilitiesDoesNotTakeTheOther()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var source = game.Enter(you, Lier);
        var ours = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        var grant = Assert.Single(source.Abilities.OfType<StaticFlashbackGrantDef.Grant>());
        var protection = Assert.Single(source.Abilities.OfType<SpellsCannotBeCounteredAbility>());
        Assert.True(source.RemoveAbility(grant));
        Assert.Empty(Offers(game, you, ours));

        var opposing = game.Place(game.Bob, Instant, ZoneType.Hand);
        game.AddMana(game.Bob, "{1}{W}");
        Assert.True(await game.CastAsync(game.Bob, opposing));
        Assert.False(CounterRules.CanBeCountered(game.Services.Stack.Top!));
        await game.ResolveAsync();

        source.AddAbility(grant);
        Assert.True(source.RemoveAbility(protection));
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, ours))));
        Assert.True(CounterRules.CanBeCountered(game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, ours.Zone);
    }

    [Fact]
    public async Task TwoProvidersAndAnAbilityLossAreReadImmediately()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var source = game.Enter(you, Lier);
        var other = game.Enter(you, Return);
        var instant = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        Assert.Single(Offers(game, you, instant));

        var suppressor = await game.EnterAsync(game.Bob, "Dress Down");
        await game.ResolveAsync();
        Assert.Single(Offers(game, you, instant)); // The enchantment still grants it.
        game.Leave(other, ZoneType.Graveyard);
        Assert.Empty(Offers(game, you, instant));
        game.Leave(suppressor, ZoneType.Graveyard);
        Assert.Single(Offers(game, you, instant));

        game.Leave(source, ZoneType.Graveyard);
        Assert.Empty(Offers(game, you, instant));
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    public async Task EqualManaPricesKeepTheirOwnExtraCosts(bool printed, int lifePaid)
    {
        var origin = printed ? FlashbackOrigin.Printed : FlashbackOrigin.Static;
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Return);
        var definition = CardDefinition.Sorcery("Equal prices", "{U}")
            .WithAbility(new FlashbackDef(new([new CostDef.Mana("{U}"), new CostDef.Life(3)])))
            .Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1))).Build();
        var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Graveyard);
        game.AddMana(you, "{U}");
        var offers = Offers(game, you, card).ToArray();
        Assert.Equal(2, offers.Length);
        var chosen = offers.Single(o => ((FlashbackAlternativeCost)o.AlternativeCost!).Origin == origin);
        Assert.True(await game.ActAsync(you, chosen));
        Assert.Equal(20 - lifePaid, you.LifeTotal);
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task APrintedCostAndTemporaryGrantSurviveLossOfTheStaticGrant()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var source = game.Enter(you, Return);
        var card = game.Place(you, "Think Twice", ZoneType.Graveyard);
        game.AddMana(you, "{2}{U}");
        card.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);

        var ways = Offers(game, you, card).Select(cast => Assert.IsType<FlashbackAlternativeCost>(cast.AlternativeCost))
            .ToDictionary(cost => cost.Origin, cost => cost.AlternativeManaCost);
        Assert.Equal(ManaCost.Parse("{2}{U}"), ways[FlashbackOrigin.Printed]);
        Assert.Equal(ManaCost.Parse("{1}{U}"), ways[FlashbackOrigin.Static]);
        Assert.Equal(ManaCost.Parse("{1}{U}"), ways[FlashbackOrigin.TemporaryMana]);
        game.Leave(source, ZoneType.Graveyard);
        Assert.DoesNotContain(Offers(game, you, card),
            cast => cast.AlternativeCost is FlashbackAlternativeCost { Origin: FlashbackOrigin.Static });
        Assert.Equal(2, Offers(game, you, card).Count());
    }

    [Theory]
    [InlineData("Wear // Tear", "Sol Ring", "{1}{R}")]
    [InlineData("Bonecrusher Giant // Stomp", "Grizzly Bears", "{1}{R}")]
    public async Task TheSpellFaceSuppliesItsTypesAndPrice(string name, string targetName, string price)
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Lier);
        var spell = game.Place(you, name, ZoneType.Graveyard);
        var target = game.Place(game.Bob, targetName);
        game.AddMana(you, price);
        var offer = Assert.Single(Offers(game, you, spell));
        Assert.Equal(ManaCost.Parse(price), offer.AlternativeCost!.AlternativeManaCost);
        game.Script(you).QueueTargets([target]);
        Assert.True(await game.ActAsync(you, offer));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task ASpellWithNoManaCostCannotBeCastForItAndXIsPaid()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Lier);
        var noCost = game.Place(you, "Ancestral Vision", ZoneType.Graveyard);
        var devil = game.Place(you, "Devil's Play", ZoneType.Graveyard);
        game.AddMana(you, "{2}{R}");
        Assert.Empty(Offers(game, you, noCost));
        game.SetTurn(game.Bob, StepStateType.End);
        Assert.Empty(Offers(game, you, devil));
        game.SetTurn(you);
        game.Script(you).QueueX(2);
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, devil))));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, devil.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingTheGrantAfterCastingStillExilesTheSpell(bool returnToHand)
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var source = game.Enter(you, Lier);
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        var response = game.Place(game.Bob, returnToHand ? "Venser, Shaper Savant" : "Counterspell", ZoneType.Hand);
        game.AddMana(you, "{1}{W}");
        game.AddMana(game.Bob, returnToHand ? "{2}{U}{U}" : "{U}{U}");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card))));
        game.Leave(source, ZoneType.Graveyard);
        var original = game.Services.Stack.Top!;
        if (returnToHand)
        {
            game.Script(game.Bob).QueueTargets([original]);
            Assert.True(await game.CastAsync(game.Bob, response));
        }
        else
        {
            Assert.True(await game.CastAsync(game.Bob, response, original));
        }
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Equal(20, you.LifeTotal);
    }

    private static TestGame NewGame(int seats) => new(alice: new(Deck: ["Island", "Island", "Island"]),
        bob: new(Deck: ["Island", "Island"]), carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static IEnumerable<PriorityAction.CastSpell> Offers(TestGame game, Player player, ICard card) =>
        OfferedPriorityActions.For(game.Context(player), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, card));
}
