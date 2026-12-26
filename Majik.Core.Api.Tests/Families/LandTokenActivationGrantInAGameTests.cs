using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LandTokenActivationGrantFamily.FamilyName)]
public sealed partial class LandTokenActivationGrantInAGameTests
{
    private const string Stash = "Bootleggers' Stash";
    private const string TapForTreasure = "{T}: Create a Treasure token.";
    private static LandTokenActivationGrantFamily Family => FamilyRegistry.Reader<LandTokenActivationGrantFamily>();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ControlledLandsCreateTreasureThroughTheStackAndCanSpendIt(string name)
    {
        using var game = new TestGame(carol: new());
        var you = game.Carol;
        game.SetTurn(you);
        var source = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "5G");
        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        var forest = (Permanent)await game.EnterAsync(you, "Forest");
        var rival = (Permanent)game.Place(game.Bob, "Forest");
        var bearer = (Permanent)game.Place(you, "Grizzly Bears");
        var spell = game.Place(you, "Universal Automaton", ZoneType.Hand);
        game.Services.Effects.SyncAbilityGrants();

        Assert.Empty(Grants(bearer));
        Assert.Empty(Grants(rival));
        var activation = Assert.Single(Grants(forest));
        Assert.False(await game.ActivateAsync(game.Bob, activation));
        Assert.False(forest.IsTapped);
        Assert.True(await game.ActivateAsync(you, activation));
        Assert.True(forest.IsTapped);
        Assert.False(await game.ActivateAsync(you, activation));
        Assert.Empty(Treasures(you));
        Assert.Equal(0, you.ManaPool.Total);
        var stacked = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        Assert.Equal(forest.Ref, stacked.SourceObject);
        Assert.Same(you, stacked.Controller);
        await game.ResolveAsync();

        var treasure = Assert.Single(Treasures(you));
        var token = treasure.Ref;
        Assert.Same(you, treasure.Owner);
        Assert.False(treasure.IsTapped);
        game.Script(you).QueueMana(request => PaymentAnswer.Of(request.PlanWith([ManaAbilityUse.Of(treasure, 0)])));
        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(ZoneType.Stack, spell.Zone);
        Assert.Equal(1, Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).ManaSpent.From(token));
        Assert.Empty(Treasures(you));
    }

    [Fact]
    public async Task ChangingControllersAndRemovingTheSourceDoNotChangeAStackedActivation()
    {
        using var game = new TestGame(carol: new());
        var stash = (Permanent)game.Place(game.Alice, Stash);
        var aliceLand = (Permanent)game.Place(game.Alice, "Forest");
        var bobLand = (Permanent)game.Place(game.Bob, "Swamp");
        var carolLand = (Permanent)game.Place(game.Carol, "Island");
        game.Services.Effects.SyncAbilityGrants();
        var original = Assert.Single(Grants(aliceLand));

        game.Services.Effects.Register(ControlEffects.Gain(stash, game.Bob));
        game.Services.Effects.SyncAbilityGrants();
        Assert.Empty(Grants(aliceLand));
        Assert.Empty(Grants(carolLand));
        Assert.False(await game.ActivateAsync(game.Alice, original));
        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(Grants(bobLand))));

        game.Services.Effects.Register(ControlEffects.Gain(bobLand, game.Carol));
        game.Services.Effects.SyncAbilityGrants();
        Assert.Empty(Grants(bobLand));
        var newLand = (Permanent)await game.EnterAsync(game.Bob, "Mountain");
        game.Services.Effects.SyncAbilityGrants();
        Assert.Single(Grants(newLand));
        game.Leave(stash, ZoneType.Graveyard);
        game.Services.Effects.SyncAbilityGrants();
        Assert.Empty(Grants(newLand));
        await game.ResolveAsync();
        Assert.Same(game.Carol, bobLand.Controller);
        Assert.Single(Treasures(game.Bob));
        Assert.Empty(Treasures(game.Carol));
    }

    [Fact]
    public async Task CopyingTheSourceAddsIndependentGrantsAndCopyingItAwayWithdrawsOne()
    {
        using var game = new TestGame();
        var stash = (Permanent)game.Place(game.Alice, Stash);
        var copy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var donor = (Permanent)game.Place(game.Bob, "Ornithopter");
        var land = (Permanent)await game.EnterAsync(game.Alice, "Dryad Arbor");
        game.Place(game.Alice, "Doubling Season");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, stash);
        game.Services.Effects.SyncAbilityGrants();
        Assert.Equal(2, Grants(land).Count());

        CopyEffects.RegisterCopy(game.Services.Effects, stash, donor);
        game.Services.Effects.SyncAbilityGrants();
        var granted = Assert.Single(Grants(land));
        Assert.False(await game.ActivateAsync(game.Alice, granted));
        Assert.False(land.IsTapped);
        land.ClearSummoningSickness();
        Assert.True(await game.ActivateAsync(game.Alice, granted));
        await game.ResolveAsync();
        Assert.Equal(2, Treasures(game.Alice).Count());
    }

    private static IEnumerable<ActivatedAbility> Grants(Permanent land) => land.Abilities.OfType<ActivatedAbility>()
        .Where(ability => ability.Label == TapForTreasure);

    private static IEnumerable<Permanent> Treasures(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Treasure));
}
