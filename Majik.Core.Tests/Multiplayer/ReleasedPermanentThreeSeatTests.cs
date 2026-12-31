using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ReleasedPermanentThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Blood Baron of Vizkopa", 2, OpponentWordings.AnOpponent)]
    public void TheThirdSeatsLifeSufficesWhileTheControllerHasThirtyLife()
    {
        using var game = new TestGame(carol: new());
        var baron = (Permanent)game.Place(game.Alice, "Blood Baron of Vizkopa");
        game.Bob.SetLifeTotal(11);
        game.Carol.SetLifeTotal(10);
        game.Alice.SetLifeTotal(29);
        Check(4, false);
        game.Alice.SetLifeTotal(30);
        Check(10, true);
        game.Carol.SetLifeTotal(11);
        Check(4, false);

        void Check(int size, bool flies)
        {
            Assert.Equal(size, baron.GetEffectivePower());
            Assert.Equal(size, baron.GetEffectiveToughness());
            Assert.Equal(flies, baron.HasEffectiveKeyword("Flying"));
        }
    }

    [Fact]
    [ThreeSeatProof("Spectrum Sentinel", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheNonbasicLandOfEitherOpponentTriggers()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Spectrum Sentinel");
        await game.EnterAsync(game.Alice, "Command Tower");
        await game.EnterAsync(game.Carol, "Forest");
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
        await game.EnterAsync(game.Carol, "Command Tower");
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
        await game.EnterAsync(game.Bob, "Command Tower");
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Soldier of the Pantheon", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheMulticoloredSpellOfEitherOpponentTriggers()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Soldier of the Pantheon");
        await Cast(game.Alice, "Watchwolf", "GW");
        await Cast(game.Carol, "Grizzly Bears", "1G");
        Assert.Equal(20, game.Alice.LifeTotal);
        await Cast(game.Carol, "Watchwolf", "GW");
        Assert.Equal(21, game.Alice.LifeTotal);
        await Cast(game.Bob, "Watchwolf", "GW");
        Assert.Equal(22, game.Alice.LifeTotal);

        async Task Cast(Majik.Core.Players.Player caster, string name, string mana)
        {
            game.SetTurn(caster);
            var spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, mana);
            Assert.True(await game.CastAsync(caster, spell));
            await game.ResolveAsync();
        }
    }

    [Fact]
    [ThreeSeatProof("Chains of Custody", 2, OpponentWordings.AnOpponent)]
    public async Task TheAuraCanExileTheThirdSeatsPermanent()
    {
        using var game = new TestGame(carol: new());
        var host = game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Sol Ring");
        var target = game.Place(game.Carol, "Grizzly Bears");
        var land = game.Place(game.Carol, "Forest");
        var aura = game.Place(game.Alice, "Chains of Custody", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Contains(other, request.LegalCandidates);
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(host, request.LegalCandidates);
            Assert.DoesNotContain(land, request.LegalCandidates);
            return [target];
        };
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }

    [Fact]
    [ThreeSeatProof("Betrayal", 1, OpponentWordings.AnOpponent)]
    public async Task AnOpponentOnlyAuraFallsOffWhenItsThirdSeatCreatureChangesSides()
    {
        using var game = new TestGame(carol: new());
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var other = game.Place(game.Bob, "Grizzly Bears");
        var third = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Betrayal", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Contains(other, request.LegalCandidates);
            Assert.Contains(third, request.LegalCandidates);
            Assert.DoesNotContain(yours, request.LegalCandidates);
            return [third];
        };
        Assert.True(await game.CastAsync(game.Alice, aura));
        await game.ResolveAsync();
        Assert.Same(third, aura.AttachedTo);

        third.ChangeController(game.Alice);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(aura.AttachedTo);
    }

    [Theory]
    [ThreeSeatCase("Keen Sense", 2, OpponentWordings.AnOpponent, "G", false)]
    [ThreeSeatCase("Ophidian Eye", 3, OpponentWordings.AnOpponent, "2U", false)]
    [ThreeSeatCase("Sleeper's Robe", 3, OpponentWordings.AnOpponent, "UB", true)]
    public async Task TheAuraDrawsWhenItsBearerDamagesTheThirdSeat(string name, string mana, bool combat)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Forest"]), carol: new());
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var aura = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, aura, bearer));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) DamageFunnel.Deal(game.Alice, 1, bearer);
        await game.ResolveAsync();
        Assert.Empty(game.Alice.Zones.Hand.CardsView);

        game.Script(game.Alice).QueueYesNo(true);
        if (combat)
        {
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new(bearer, game.Carol)]));
            await game.RunTurnAsync(game.Bob);
        }
        else
        {
            using (game.Game.EnterScope()) DamageFunnel.Deal(game.Carol, 1, bearer);
            await game.ResolveAsync();
        }

        Assert.Equal("Forest", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
    }

    [Fact]
    [ThreeSeatProof("Slimefoot, the Stowaway", 1, OpponentWordings.EachOpponent)]
    public async Task AControlledSaprolingDyingDrainsBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Slimefoot, the Stowaway");
        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        var saproling = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(saproling, ZoneType.Battlefield, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(new[] { 21, 19, 19 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Theory]
    [ThreeSeatCase("Putrid Warrior", 1, OpponentWordings.EachPlayer, 0, -1, ModeArgument = 0)]
    [ThreeSeatCase("Putrid Warrior", 1, OpponentWordings.EachPlayer, 1, 1, ModeArgument = 0)]
    public async Task EachModeReachesTheThirdSeat(string name, int mode, int change)
    {
        using var game = new TestGame(carol: new());
        var warrior = (Permanent)game.Place(game.Alice, name);
        game.Script(game.Alice).QueueMode(mode);
        using (game.Game.EnterScope()) DamageFunnel.Deal(game.Carol, 1, warrior);
        await game.ResolveAsync();
        // Carol also took the 1 damage that triggered it (CR 603.2).
        Assert.Equal(new[] { 20 + change, 20 + change, 19 + change }, game.Players.Select(seat => seat.LifeTotal));
    }
}
