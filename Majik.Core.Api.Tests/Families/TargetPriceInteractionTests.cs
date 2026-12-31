using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Prices read from the targets beside each other and beside what else sets a price: a tax, a discount, Strive, a
/// minimum, a free cast, a flashback, a copy, a change of control, and a source that is gone before the mana is paid.</summary>
public sealed class TargetPriceInteractionTests
{
    /// <summary>CR 118.9d: a cast without paying its mana cost still pays every increase.</summary>
    [Fact]
    public async Task AFreeStriveSpellPaysForItsSecondTargetAndTheTax()
    {
        using var game = Table.New(atLeast: 4);
        var taxed = game.Place(game.Bob, "Boreal Elemental");
        var other = game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Blinding Flare", ZoneType.Exile);
        ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        game.AddMana(game.Alice, "2R");
        var option = Assert.Single(CastOptions.Candidates(game.Alice, game.Context()), way => way.Card == spell);
        game.Script(game.Alice).QueueTargets([taxed, other]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: option.Alternative)));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    /// <summary>CR 601.2f: the minimum of Trinisphere is applied to the reduced total.</summary>
    [Fact]
    public async Task AMinimumStandsAfterTheDiscount()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Bob, "Trinisphere");
        await CastsForExactly(game, "Luminous Rebuke", "1W", "1", Tapped(game));
    }

    [Fact]
    public async Task ADiscountMeetsATaxAndNeverTakesColouredMana()
    {
        using var game = Table.New(atLeast: 4);
        var killian = game.Place(game.Alice, "Killian, Ink Duelist");
        var taxed = game.Place(game.Bob, "Boreal Elemental");
        var spell = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.AddMana(game.Alice, "BB");
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Same(killian, Assert.Single(request.LegalCandidates));
            throw new CastCancelledException();
        });
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, spell));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, spell, taxed));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        // Five less than {4}{W} is {W} (CR 118.7a).
        await CastsForExactly(game, "Luminous Rebuke", "", "W", Tapped(game));
    }

    /// <summary>CR 109.5: the tax is its controller's now, whoever owns it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenTaxFollowsItsController(bool stolenByTheCaster)
    {
        using var game = Table.New(atLeast: 4);
        var (owner, thief) = stolenByTheCaster ? (game.Bob, game.Alice) : (game.Alice, game.Bob);
        var taxing = (Permanent)game.Place(owner, "Boreal Elemental");
        game.Services.Effects.Register(ControlEffects.Gain(taxing, thief));
        await CastsForExactly(game, "Murder", stolenByTheCaster ? "BB" : "1BB", stolenByTheCaster ? "1" : "2", taxing);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, taxing.Zone);
    }

    /// <summary>CR 601.2f, 601.2g: the total is locked before mana is made, so its source may be sacrificed for that mana.</summary>
    [Fact]
    public async Task ThePriceStaysWhenItsSourceIsSacrificedForTheMana()
    {
        using var game = Table.New(atLeast: 4);
        var killian = (Permanent)game.Place(game.Alice, "Killian, Ink Duelist");
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var swamp = game.Place(game.Alice, "Swamp");
        var target = game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.Script(game.Alice).QueueManaFrom(altar, swamp);
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        Assert.Equal(ZoneType.Graveyard, killian.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task AFlashbackPaysForEachFurtherTarget()
    {
        using var game = Table.New(atLeast: 4);
        var spell = game.Place(game.Alice, "Consign to Dust", ZoneType.Graveyard);
        var (first, second) = (game.Place(game.Bob, "Sol Ring"), game.Place(game.Bob, "Glorious Anthem"));
        var mage = game.Place(game.Alice, "Snapcaster Mage", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, mage));
        game.Script(game.Alice).QueueTargets([spell]);
        await game.ResolveAsync();

        game.AddMana(game.Alice, "4GG");
        var flashback = Assert.Single(CastOptions.Candidates(game.Alice, game.Context()), way => way.Card == spell);
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: flashback.Alternative)));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    /// <summary>CR 707.10: a copy isn't cast, so no price is asked for its targets.</summary>
    [Fact]
    public async Task ACopyKeepsBothTargetsAndPaysNothing()
    {
        using var game = Table.New(atLeast: 4);
        var (first, second) = (game.Place(game.Bob, "Sol Ring"), game.Place(game.Bob, "Glorious Anthem"));
        var spell = game.Place(game.Alice, "Consign to Dust", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        var copying = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, copying, game.Services.Stack.Top!));
        game.Script(game.Bob).OtherTargets = _ => [];
        var copies = game.Record<SpellCopiedEvent>();
        await game.ResolveAsync();
        Assert.Equal(2, Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(copies).Spell).ChosenTargets.Count);
        Assert.Empty(game.Script(game.Bob).ActionsReversed);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    /// <summary>CR 702.26b: a phased-out permanent is treated as though it doesn't exist.</summary>
    [Fact]
    public async Task APhasedOutSourceChangesNoPrice()
    {
        using var game = Table.New(atLeast: 4);
        ((Permanent)game.Place(game.Alice, "Killian, Ink Duelist")).SetPhasedStatus(new(game.Alice.Id));
        await CastsForExactly(game, "Murder", "BB", "1", game.Place(game.Bob, "Hill Giant"));
    }

    private static Permanent Tapped(TestGame game)
    {
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        target.Tap();
        return target;
    }

    // Not offered with one mana less, and paid with exactly this.
    private static async Task CastsForExactly(TestGame game, string name, string tooLittle, string more, ICard target)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        if (tooLittle.Length > 0) game.AddMana(game.Alice, tooLittle);
        Assert.NotNull(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null));
        game.AddMana(game.Alice, more);
        Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Null(spell.PendingCastTargets);
    }
}
