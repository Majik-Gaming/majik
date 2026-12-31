using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WatchedDamageThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Chandra's Pyreling", 1, OpponentWordings.AnOpponent, 1, true)]
    [ThreeSeatCase("Chandra's Spitfire", 2, OpponentWordings.AnOpponent, 3, false)]
    public async Task NoncombatDamageToTheThirdSeatPumpsTheWatcher(string name, int increase, bool doubleStrike)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var dealer = game.Place(game.Alice, "Grizzly Bears");
        var power = source.GetEffectivePower();
        DamageFunnel.Deal(game.Alice, 1, dealer);
        DamageFunnel.Deal(game.Bob, 1, dealer, combat: true);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        DamageFunnel.Deal(game.Carol, 1, dealer);
        await game.ResolveAsync();
        Assert.Equal(power + increase, source.GetEffectivePower());
        Assert.Equal(doubleStrike, source.HasEffectiveKeyword("Double strike"));
    }

    [Fact]
    [ThreeSeatProof("Farsight Mask", 1, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsSourceOffersTheArtifactControllerADraw()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Farsight Mask");
        var card = game.Place(game.Alice, "Forest", ZoneType.Library);
        var dealer = game.Place(game.Carol, "Grizzly Bears");
        DamageFunnel.Deal(game.Bob, 1, dealer);
        DamageFunnel.Deal(game.Alice, 1, game.Place(game.Alice, "Grizzly Bears"));
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        game.Script(game.Alice).QueueYesNo(true);
        DamageFunnel.Deal(game.Alice, 1, dealer);
        await game.ResolveAsync();
        Assert.Single(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(ZoneType.Hand, card.Zone);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        Assert.Empty(game.Carol.Zones.Hand.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Kazarov, Sengir Pureblood", 2, OpponentWordings.AnOpponent)]
    public async Task ACreatureOfTheThirdSeatAddsTheCounter()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Kazarov, Sengir Pureblood");
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var third = game.Place(game.Carol, "Hill Giant");
        DamageFunnel.Deal(yours, 1, source);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        DamageFunnel.Deal(third, 1, source);
        await game.ResolveAsync();
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [ThreeSeatProof("Massacre Girl, Most Wanted", 1, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("Massacre Girl, Most Wanted", 2, OpponentWordings.AnOpponent)]
    public async Task ADeathCanDamageOnlyTheThirdSeatAndAddTheCounter()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Massacre Girl, Most Wanted");
        var creature = game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();
        var candidates = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(game.Bob, candidates);
        Assert.Contains(game.Carol, candidates);
        Assert.DoesNotContain(game.Alice, candidates);
        Assert.Equal(new[] { 21, 20, 19 }, game.Players.Select(player => player.LifeTotal));
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [ThreeSeatProof("Pain Magnification", 1, OpponentWordings.AnOpponent)]
    public async Task OnlyTheOpponentHurtByOneSourceDiscards()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Pain Magnification");
        var first = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Hill Giant");
        var held = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var discarded = game.Place(game.Carol, "Island", ZoneType.Hand);
        game.Script(game.Carol).QueueChoice(_ => [discarded]);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Carol, 1, first);
            DamageFunnel.Deal(game.Carol, 2, second);
        }
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        DamageFunnel.Deal(game.Carol, 3, first);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, discarded.Zone);
        Assert.Equal(ZoneType.Hand, held.Zone);
    }

    [Fact]
    [ThreeSeatProof("Satyr Firedancer", 1, OpponentWordings.AnOpponent)]
    public async Task TheDamageTargetMustBelongToThePlayerHitByTheSpell()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Satyr Firedancer");
        var bobsCreature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carolsCreature = (Permanent)game.Place(game.Carol, "Ancient Brontodon");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, bolt, game.Carol));
        game.Script(game.Alice).QueueTargets([carolsCreature]);
        await game.ResolveAsync();

        var candidates = game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates;
        Assert.Contains(carolsCreature, candidates);
        Assert.DoesNotContain(bobsCreature, candidates);
        Assert.Equal(3, carolsCreature.MarkedDamage);
        Assert.Equal(0, bobsCreature.MarkedDamage);
        Assert.Equal(new[] { 20, 20, 17 }, game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Niv-Mizzet, Visionary", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Molten Lavamancer", 2, OpponentWordings.AnOpponent)]
    public async Task DamageToTwoOpponentsDrawsForEachHitAndMakesOnlyOneToken()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Niv-Mizzet, Visionary");
        game.Place(game.Alice, "Molten Lavamancer");
        var dealer = game.Place(game.Alice, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 1, dealer);
            DamageFunnel.Deal(game.Carol, 2, dealer);
            DamageFunnel.Deal(game.Alice, 1, dealer);
        }
        await game.ResolveAsync();

        Assert.Equal(3, game.Alice.Zones.Hand.CardsView.Count);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true });
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        Assert.Empty(game.Carol.Zones.Hand.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Retaliator Griffin", 2, OpponentWordings.AnOpponent)]
    public async Task CounterChoiceUsesOnlyDamageFromAnOpponentsSource()
    {
        using var game = new TestGame(carol: new());
        var griffin = (Permanent)game.Place(game.Alice, "Retaliator Griffin");
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Carol, "Grizzly Bears");
        DamageFunnel.Deal(game.Alice, 1, yours);
        DamageFunnel.Deal(game.Bob, 1, theirs);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        game.Script(game.Alice).QueueYesNo(true);
        DamageFunnel.Deal(game.Alice, 2, theirs);
        await game.ResolveAsync();

        Assert.Single(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(2, griffin.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [ThreeSeatProof("Master of Barbs", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Wildfire Elemental", 1, OpponentWordings.AnOpponent)]
    public async Task NoncombatDamageToEitherOpponentPumpsYourCreatures()
    {
        using var game = new TestGame(carol: new());
        var master = game.Place(game.Alice, "Master of Barbs");
        var wildfire = game.Place(game.Alice, "Wildfire Elemental");
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        DamageFunnel.Deal(game.Alice, 1, dealer);
        DamageFunnel.Deal(game.Carol, 1, dealer, combat: true);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        DamageFunnel.Deal(game.Carol, 1, dealer);
        var singleHit = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Single(singleHit, trigger => trigger.Source == master);
        Assert.Single(singleHit, trigger => trigger.Source == wildfire);
        await game.ResolveAsync();
        Assert.Equal(4, dealer.GetEffectivePower());

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 1, dealer);
            DamageFunnel.Deal(game.Carol, 1, dealer);
        }
        var simultaneousHits = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Single(simultaneousHits, trigger => trigger.Source == master);
        Assert.Equal(2, simultaneousHits.Count(trigger => trigger.Source == wildfire));
        await game.ResolveAsync();
        Assert.Equal(7, dealer.GetEffectivePower());
    }
}
