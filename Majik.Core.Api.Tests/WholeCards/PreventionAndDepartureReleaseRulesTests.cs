using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("NotAGuard", "plays complete cards together")]
public sealed class PreventionAndDepartureReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task ACopyOfABanAuraRestrictsItsOwnHostUntilTheCopyLeaves(int seats) =>
        PermanentBanGame.PlayCopiedAura("Arrest", seats);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task KickerCantSacrificeTwoLandsWithOnlyOneInPlay(int seats) =>
        KickedSpellGame.RejectsKickingWithOneLand(seats);

    [Theory]
    [InlineData("Final Flourish", 2)]
    [InlineData("Final Flourish", 4)]
    [InlineData("Stomped by the Foot", 2)]
    [InlineData("Stomped by the Foot", 4)]
    public Task TheCreatureSacrificedForKickerIsNoLongerALegalTarget(string name, int seats) =>
        KickedSpellGame.TargetSacrificedForKickerIsIllegal(name, seats);

    [Theory]
    [InlineData(2, "Maze of Ith", "", false)]
    [InlineData(4, "Maze of Ith", "", false)]
    [InlineData(2, "Ith, High Arcanist", "", false)]
    [InlineData(4, "Ith, High Arcanist", "", false)]
    [InlineData(2, "Ebony Horse", "2", true)]
    [InlineData(4, "Ebony Horse", "2", true)]
    [InlineData(2, "Elvish Scout", "G", true)]
    [InlineData(4, "Elvish Scout", "G", true)]
    public async Task UntapPreservesCombatAndTheShieldFollowsOnlyTheSameObject(int seats, string name, string mana, bool own)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(you, name);
        source.ClearSummoningSickness();
        var striker = (Permanent)game.Place(own ? you : foe, "Serra Angel");
        var blocker = (Permanent)game.Place(own ? foe : you, "Wall of Stone");
        game.SetTurn(striker.Controller!, StepStateType.DeclareBlockers);
        var combat = LiveAttack.Declare(striker.Controller!, blocker.Controller!, striker);
        LiveAttack.Block(blocker, striker);
        Assert.False(striker.IsTapped); // A creature with vigilance is a legal target.
        game.AddMana(you, mana);
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), striker));
        await game.ResolveAsync();
        Assert.True(combat.IsAttacking(striker));
        Assert.True(combat.IsBlocked(striker));
        Assert.Equal(0, DamageFunnel.Deal(striker, 1, blocker, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(blocker, 1, striker, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(blocker, 1, striker));

        LiveAttack.End(striker.Controller!);
        LiveAttack.Declare(striker.Controller!, blocker.Controller!, striker);
        LiveAttack.Block(blocker, striker);
        Assert.Equal(0, DamageFunnel.Deal(blocker, 1, striker, combat: true));
        var controller = striker.Controller!;
        game.Leave(striker, ZoneType.Exile);
        game.Place(controller, striker);
        Assert.Equal(1, DamageFunnel.Deal(blocker, 1, striker, combat: true));
    }

    [Theory]
    [InlineData(2, "Ebony Horse", "2")]
    [InlineData(4, "Ebony Horse", "2")]
    [InlineData(2, "Elvish Scout", "G")]
    [InlineData(4, "Elvish Scout", "G")]
    public async Task ChangingControlInResponseMakesTheOnlyTargetIllegal(int seats, string name, string mana)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(you, name);
        source.ClearSummoningSickness();
        var striker = (Permanent)game.Place(you, "Hill Giant");
        game.SetTurn(you, StepStateType.DeclareBlockers);
        LiveAttack.Declare(you, foe, striker);
        striker.Tap();
        game.AddMana(you, mana);
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), striker));
        striker.ChangeController(foe);
        await game.ResolveAsync();
        Assert.True(striker.IsTapped);
        Assert.Equal(1, DamageFunnel.Deal(you, 1, striker, combat: true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheShieldResolvesWithoutAToken(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var you = game.Alice;
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(foe, "Hill Giant");
        game.SetTurn(foe, StepStateType.DeclareBlockers);
        LiveAttack.Declare(foe, you, attacker);
        await ScenarioKit.Cast(game, you, "Druid's Deliverance", "1G");
        await game.ResolveAsync();
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(0, DamageFunnel.Deal(you, 1, attacker, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(you, 1, attacker));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneOrMoreDeathsCountOnlyOnceAndLookBackAtDepartedWatchers(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Dramatic Finale");
        game.Place(you, "Homicide Investigator");
        game.Place(you, "Vraan, Executioner Thane");
        game.SetTurn(you);
        using var scope = game.Game.EnterScope();
        var bear = new TokenFactory.TokenSpec(2, 2, [CardSubtype.Bear]);
        var token = TokenFactory.CreateOnBattlefield(bear, you, game.Services.Zones);
        game.Leave(token, ZoneType.Graveyard);
        var yourLife = you.LifeTotal;
        var foeLife = foe.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(yourLife + 2, you.LifeTotal);
        Assert.Equal(foeLife - 2, foe.LifeTotal);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        game.SetTurn(you, turn: 2);
        game.Place(you, "Grizzly Bears");
        game.Place(you, "Hill Giant");
        await ScenarioKit.Cast(game, you, "Day of Judgment", "2WW");
        await game.ResolveAsync();
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        var inkling = Assert.Single(tokens, card => card.HasSubtype(CardSubtype.Inkling));
        Assert.Equal((3, 2), (inkling.GetEffectivePower(), inkling.GetEffectiveToughness()));
        Assert.True(inkling.HasEffectiveKeyword("Flying"));
        Assert.Single(tokens, card => card.HasSubtype(CardSubtype.Clue));
        Assert.Equal(yourLife + 4, you.LifeTotal); // Vraan was itself in the simultaneous departure.
        Assert.Equal(foeLife - 4, foe.LifeTotal);

        game.Leave(game.Place(you, "Grizzly Bears"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.HasSubtype(CardSubtype.Inkling));
    }

    /// <summary>Rules 603.6c, 701.21a: the bearer sacrificed to its own ability takes the Aura to the graveyard and so to
    /// hand; an Aura that is exiled was never put into a graveyard.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FallenIdealReturnsFromTheGraveyardAndNotFromExile(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var you = game.Alice;
        var foe = game.Players[^1];
        var host = (Permanent)game.Place(foe, "Grizzly Bears");
        var aura = await ScenarioKit.Cast(game, you, "Fallen Ideal", "2B", host);
        await game.ResolveAsync();
        game.Script(foe).QueueChoice(_ => [host]);
        Assert.True(await game.ActivateAsync(foe, Assert.Single(host.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, aura.Zone);
        Assert.Same(you, aura.Owner);

        game.AddMana(you, "2B");
        Assert.True(await game.CastAsync(you, aura, game.Place(foe, "Grizzly Bears")));
        await game.ResolveAsync();
        game.Leave(aura, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, aura.Zone);
    }

    /// <summary>Rules 603.10a, 400.7: the Aura sees its host die beside it, and finds only the card that death made.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ShadesFormReturnsTheCreatureThatDiedBesideItUnderItsController(int seats, bool cardIsGone)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var host = (Permanent)game.Place(foe, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, "Shade's Form", "1BB", host);
        await game.ResolveAsync();
        if (cardIsGone)
        {
            game.Leave(host, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(host, ZoneType.Graveyard, ZoneType.Exile);
        }
        else await ScenarioKit.Cast(game, game.Alice, "Planar Cleansing", "3WWW");
        await game.ResolveAsync();

        Assert.Equal(cardIsGone ? ZoneType.Exile : ZoneType.Battlefield, host.Zone);
        Assert.Same(foe, host.Owner);
        if (!cardIsGone) Assert.Same(game.Alice, host.Controller);
    }

    /// <summary>Rules 601.2f-h: the counters are the mana paid, after what raises and lowers the cost.</summary>
    [Theory]
    [InlineData("", 3, "3GG", 5)]
    [InlineData("", 0, "GG", 2)]
    [InlineData("Sphere of Resistance", 3, "4GG", 6)]
    [InlineData("Emerald Medallion", 3, "2GG", 4)]
    public async Task KurbisCountsTheManaThatWasPaid(string changesTheCost, int x, string mana, int counters)
    {
        foreach (var seats in (int[])[2, 4])
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            using var scope = game.Game.EnterScope();
            if (changesTheCost != "") game.Place(game.Alice, changesTheCost);
            var kurbis = (Permanent)game.Place(game.Alice, "Kurbis, Harvest Celebrant", ZoneType.Hand);
            await ScenarioKit.CastForX(game, game.Alice, kurbis, x, mana);
            await game.ResolveAsync();

            Assert.Equal(0, game.Alice.ManaPool.Total);
            Assert.Equal(counters, kurbis.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }
}
