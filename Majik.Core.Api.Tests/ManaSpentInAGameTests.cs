using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Majik-Gaming/majik#5665 step 1, shared with #5555 — CR 601.2h: the
/// mana spent to cast a spell is one record, built from what the payment
/// spent, on the spell and on the permanent it becomes. It is mana only: life
/// paid for Phyrexian mana (CR 107.4f) is not in it.
/// </summary>
public sealed class ManaSpentInAGameTests
{
    private static Spell OnTheStack(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;

    // CR 107.4f: two Phyrexian symbols paid with 4 life spend 1 mana, not the
    // cost's mana value of 3.
    [Fact]
    public async Task APhyrexianCostPaidWithLife_SpendsOnlyTheMana()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var dismember = game.Place(game.Alice, "Dismember", ZoneType.Hand);
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, dismember, target)).Should().BeTrue();

        var spell = OnTheStack(game, dismember);
        game.Alice.LifeTotal.Should().Be(16, "both {B/P} symbols were paid with 2 life each (CR 107.4f)");
        spell.ManaSpent.Total.Should().Be(1);
        spell.TotalManaSpentThisCast.Should().Be(1);
        dismember.TotalManaSpentThisCast.Should().Be(1);
        spell.WasFreeCast.Should().BeFalse("one mana was spent");
    }

    // CR 601.2h: the record is the units spent, so it knows their colours.
    [Fact]
    public async Task TheRecordHoldsTheUnitsSpent_AndTheirColours()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        var spent = OnTheStack(game, giant).ManaSpent;
        spent.Total.Should().Be(4);
        spent.OfColor(ManaColor.Red).Should().Be(2);
        spent.OfColor(ManaColor.Colorless).Should().Be(2);
        spent.DistinctColors.Should().Equal(ManaColor.Red);
        spent.Snow.Should().Be(0);
    }

    // CR 601.2f, 601.2h: the mana spent is what the reduced cost took.
    [Fact]
    public async Task ACostReduction_LowersTheManaSpent()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ruby Medallion");
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "2R");

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();

        OnTheStack(game, giant).ManaSpent.Total.Should().Be(3, "{3}{R} less {1}");
    }

    // CR 601.2f, 601.2h: and a cost increase raises it.
    [Fact]
    public async Task ACostIncrease_RaisesTheManaSpent()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Sphere of Resistance");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "1R");

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();

        OnTheStack(game, bolt).ManaSpent.Total.Should().Be(2, "{R} plus {1} for every spell");
    }

    // CR 107.3, 601.2b: each {X} in the cost is paid with X mana.
    [Fact]
    public async Task AnXSpell_SpendsXForEachXInTheCost()
    {
        using var game = new TestGame();
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, ballista)).Should().BeTrue();

        OnTheStack(game, ballista).ManaSpent.Total.Should().Be(4, "{X}{X} with X = 2");
    }

    // CR 601.2b, 601.2h: the mana of an additional cost is spent with the rest.
    [Fact]
    public async Task AKickerPaidInMana_IsPartOfTheManaSpent()
    {
        using var game = new TestGame();
        var bushwhacker = game.Place(game.Alice, "Goblin Bushwhacker", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");

        (await game.ActAsync(game.Alice, new Majik.Core.Players.Agents.PriorityAction.CastSpell(
            bushwhacker, [],
            AdditionalCosts: [new Majik.Core.Costs.KickerAdditionalCost(bushwhacker, ManaCost.Parse("{R}"))])))
            .Should().BeTrue();

        var spell = OnTheStack(game, bushwhacker);
        spell.WasKicked.Should().BeTrue();
        spell.ManaSpent.Total.Should().Be(2, "{R} and the kicker {R}");
    }

    // CR 702.66: exiled cards pay for generic mana but are not mana.
    [Fact]
    public async Task Delve_PaysWithCards_NotMana()
    {
        using var game = new TestGame();
        var angler = game.Place(game.Alice, "Gurmag Angler", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "3B");
        game.Script(game.Alice).QueueChoice(options => options.Take(3).ToList());

        (await game.CastAsync(game.Alice, angler)).Should().BeTrue();

        var spell = OnTheStack(game, angler);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty("three cards were exiled for {3}");
        spell.ManaSpent.Total.Should().Be(4, "{6}{B} less three exiled cards");
    }

    // CR 601.2h: a spell that costs {0} spends no mana.
    [Fact]
    public async Task ACostOfZero_SpendsNothing_AndIsAFreeCast()
    {
        using var game = new TestGame();
        var ornithopter = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);

        (await game.CastAsync(game.Alice, ornithopter)).Should().BeTrue();

        var spell = OnTheStack(game, ornithopter);
        spell.ManaSpent.Should().BeSameAs(ManaSpent.None);
        spell.WasFreeCast.Should().BeTrue();
        spell.TotalManaSpentThisCast.Should().Be(0);
    }

    // CR 707.10: a copy of a spell is not cast, so it has no mana spent; the
    // spell that was copied keeps its own.
    [Fact]
    public async Task ACopyOfASpell_HasNoManaSpent()
    {
        using var game = new TestGame();
        var targeted = game.Record<Majik.Core.Domain.DomainEvents.TargetsChosenEvent>();
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var twincast = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        var original = OnTheStack(game, bolt);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([original]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.CastAsync(game.Alice, twincast)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(14, "the Bolt and its copy each dealt 3");
        var copy = targeted.Select(e => e.StackObject).OfType<Spell>().Should().ContainSingle(s => s.IsCopy).Subject;
        copy.ManaSpent.Should().BeSameAs(ManaSpent.None);
        original.ManaSpent.Total.Should().Be(1, "the original's record is its own, untouched");
    }

    // CR 400.7d: the permanent a spell becomes knows how it was cast; it is a
    // new object when it changes zone.
    [Fact]
    public async Task ThePermanentKeepsTheRecord_UntilItChangesZone()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.ManaSpent.Total.Should().Be(2);
        bears.ManaSpent.OfColor(ManaColor.Green).Should().Be(1);

        game.Leave(bears, ZoneType.Graveyard);

        bears.ManaSpent.Should().BeSameAs(ManaSpent.None);
        bears.TotalManaSpentThisCast.Should().Be(0);
    }

    // A card that was never cast (placed, put onto the battlefield) has none.
    [Fact]
    public void ACardNeverCast_HasNoManaSpent()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        bears.ManaSpent.Should().BeSameAs(ManaSpent.None);
    }

    // CR 702.51a: a creature tapped for convoke pays for mana and is not mana.
    [Fact]
    public async Task Convoke_PaysWithCreatures_NotMana()
    {
        using var game = new TestGame();
        var merrow = game.Place(game.Alice, "Merrow Skyswimmer", ZoneType.Hand);
        game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{C}{C}{C}");
        game.Script(game.Alice).QueueChoice(options => options);

        (await game.CastAsync(game.Alice, merrow)).Should().BeTrue();

        var spent = OnTheStack(game, merrow).ManaSpent;
        spent.Total.Should().Be(3, "{3}{W/U}{W/U} less two creatures");
        spent.DistinctColors.Should().BeEmpty("the white creatures are not white mana");
    }

    // CR 702.126a: the same for an artifact tapped for improvise.
    [Fact]
    public async Task Improvise_PaysWithArtifacts_NotMana()
    {
        using var game = new TestGame();
        var kappa = game.Place(game.Alice, "Kappa Cannoneer", ZoneType.Hand);
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Alice, "Memnite");
        game.AddMana(game.Alice, "3U");
        game.Script(game.Alice).QueueChoice(options => options);

        (await game.CastAsync(game.Alice, kappa)).Should().BeTrue();

        OnTheStack(game, kappa).ManaSpent.Total.Should().Be(4, "{5}{U} less two artifacts");
    }

    // CR 107.4f: a cost paid with life alone spends no mana, which is what
    // "if no mana was spent to cast it" asks.
    [Theory]
    [InlineData(false, 13)] // 2 life for {R/P}, and 5 from Roiling Vortex
    [InlineData(true, 20)]
    public async Task APhyrexianSymbolPaidWithLifeAlone_IsNoManaSpent_ForAWatcher(bool withMana, int life)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Roiling Vortex");
        var shot = game.Place(game.Alice, "Gut Shot", ZoneType.Hand);
        if (withMana) game.AddMana(game.Alice, "R");

        (await game.CastAsync(game.Alice, shot, game.Bob)).Should().BeTrue();
        var spell = OnTheStack(game, shot);
        spell.ManaSpent.IsEmpty.Should().Be(!withMana);
        spell.WasFreeCast.Should().Be(!withMana);
        while (!game.Services.Stack.IsEmpty) await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
        game.Bob.LifeTotal.Should().Be(19);
    }

    // CR 118.9, 702.34a: an alternative cost's mana is the mana spent.
    [Fact]
    public async Task AFlashbackCost_IsTheManaSpent()
    {
        using var game = new TestGame();
        var looting = game.Place(game.Alice, "Faithless Looting", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2R");

        (await game.ActAsync(game.Alice, new Majik.Core.Players.Agents.PriorityAction.CastSpell(
            looting, [], AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(ManaCost.Parse("{2}{R}")))))
            .Should().BeTrue();

        OnTheStack(game, looting).ManaSpent.Total.Should().Be(3);
    }

    // CR 118.9, 601.2f: a spell cast without paying its mana cost spends no mana
    // unless a cost increase is paid.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task ACastWithoutPaying_SpendsOnlyWhatIsAddedToIt(bool taxed, int spent)
    {
        using var game = new TestGame();
        if (taxed) game.Place(game.Bob, "Sphere of Resistance");
        game.AddMana(game.Alice, "1");
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Exile);
        var context = game.Context(game.Alice);
        Spell? cast = null;
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.SpellCastEvent>(e => cast = e.Spell as Spell);

        await new Majik.Core.Game.SpellCastFlow(game.Services.Stack, game.Services.Zones, game.Services.EventBus).CastAsync(
            game.Alice, giant, Majik.Core.Game.SpellDefinition.Of(), game.Script(game.Alice), context,
            alternativeCost: new Majik.Core.Costs.CastFromExileAlternativeCost("Cast without paying its mana cost", ManaCost.Zero),
            payment: Majik.Core.Game.CastPayment.InFlow(Majik.Core.Payments.PaymentContext.For(game.Alice)),
            byEffect: Majik.Core.Game.EffectCast.WithoutPaying());

        cast.Should().NotBeNull();
        cast!.ManaSpent.Total.Should().Be(spent);
        cast.WasFreeCast.Should().Be(!taxed);
    }

    // CR 707.10, 608.3f: the token a copy of a permanent spell becomes was not
    // cast; the copied spell's own permanent keeps its record.
    [Fact]
    public async Task TheTokenACopiedPermanentSpellBecomes_HasNoManaSpent()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, OnTheStack(game, bears));

        while (!game.Services.Stack.IsEmpty) await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Card>()
            .Should().ContainSingle(c => c.Name == "Grizzly Bears" && c != bears).Subject;
        token.ManaSpent.Should().BeSameAs(ManaSpent.None);
        bears.ManaSpent.Total.Should().Be(2);
    }

    // CR 400.7: a permanent that leaves and returns is a new object, never cast.
    [Fact]
    public async Task APermanentThatReturns_HasNoManaSpent()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();

        game.Leave(bears, ZoneType.Exile);
        game.Enter(game.Alice, bears);

        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.ManaSpent.Should().BeSameAs(ManaSpent.None);
    }

    // CR 106.3, 400.7: the source is the object that made the mana, also when
    // making it took that object off the battlefield.
    [Fact]
    public async Task ManaFromASacrificedTreasure_NamesTheTreasureThatWas()
    {
        using var game = new TestGame();
        var treasure = (Permanent)Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(game.Alice, treasure);
        var source = treasure.Ref;
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var red = treasure.Abilities.OfType<Majik.Core.Abilities.IManaAbility>().First(a => a.ManaGenerated.Red > 0);
        (await game.ActAsync(game.Alice, new Majik.Core.Players.Agents.PriorityAction.ActivateManaAbility(treasure, red)))
            .Should().BeTrue();

        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();

        treasure.Zone.Should().NotBe(ZoneType.Battlefield);
        OnTheStack(game, bolt).ManaSpent.From(source).Should().Be(1);
    }
}
