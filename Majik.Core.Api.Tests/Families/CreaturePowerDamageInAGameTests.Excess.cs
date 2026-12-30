using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreaturePowerDamageInAGameTests
{
    private const string RamThrough = "Ram Through";
    private const string Excess = CreaturePowerDamageFamily.TrampleExcess;

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Excess)]
    public Task ExcessBaseline()
    {
        var proof = new CreaturePowerDamageProof();
        return ProofRunner.For(proof).Baseline(Assert.Single(proof.PoolReadings, reading => reading.Parameters == Excess));
    }

    [Theory]
    [InlineData(true, false, 2, 3)]
    [InlineData(true, true, 1, 4)]
    [InlineData(false, false, 5, 0)]
    public async Task ExcessUsesMarkedDamageAndTheDealersCurrentKeywords(
        bool trample, bool deathtouch, int toCreature, int toController)
    {
        using var game = new TestGame();
        var dealer = Body(game, game.Alice, "Rumbling Baloth", 5, 7);
        var recipient = Body(game, game.Bob, "Wall of Stone", 0, 3);
        DamageFunnel.Deal(recipient, 1, dealer);
        var hits = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, game.Alice, RamThrough, "{1}{G}", dealer, recipient);
        if (trample) game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
        if (deathtouch) game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Deathtouch"));

        await game.ResolveAsync();

        CheckHit(Assert.Single(hits, hit => ReferenceEquals(hit.TargetCard, recipient)), dealer, recipient, toCreature);
        Assert.Equal(20 - toController, game.Bob.LifeTotal);
        if (toController > 0)
        {
            var excess = Assert.Single(hits, hit => ReferenceEquals(hit.TargetPlayer, game.Bob));
            Assert.Same(dealer, excess.SourceCard);
            Assert.Equal(DamageType.Ability, excess.DamageType);
            Assert.Equal(toController, excess.Amount);
        }
        Assert.Equal(toController > 0 ? 2 : 1, hits.Count);
        Assert.Equal(ZoneType.Graveyard, recipient.Zone);
        Assert.Equal(0, dealer.MarkedDamage);
    }

    [Theory]
    [InlineData("Liliana of the Veil", 6, 3)]
    [InlineData("Invasion of Gobakhan // Lightshield Array", 6, 3)]
    [InlineData("Liliana of the Veil", 2, 2)]
    [InlineData("Invasion of Gobakhan // Lightshield Array", 2, 2)]
    public async Task ExcessUsesTheLowestThresholdOfAnAnimatedPermanent(string name, int toughness, int keptDamage)
    {
        using var game = new TestGame();
        var dealer = Body(game, game.Alice, "Rumbling Baloth", 5, 7);
        var recipient = (Permanent)game.Place(game.Bob, name);
        game.Services.Effects.Register(TypeEffects.AddType(recipient, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(recipient, 3, toughness));
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
        if (recipient.IsBattle && keptDamage == 3) game.Script(game.Bob).QueueYesNo(false);
        var hits = game.Record<DamageDealtEvent>();

        await ScenarioKit.Cast(game, game.Alice, RamThrough, "{1}{G}", dealer, recipient);
        await game.ResolveAsync();

        CheckHit(Assert.Single(hits, hit => ReferenceEquals(hit.TargetCard, recipient)), dealer, recipient, keptDamage);
        var excess = Assert.Single(hits, hit => ReferenceEquals(hit.TargetPlayer, game.Bob));
        Assert.Same(dealer, excess.SourceCard);
        Assert.Equal(5 - keptDamage, excess.Amount);
        Assert.Equal(15 + keptDamage, game.Bob.LifeTotal);
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Excess)]
    public async Task TheSecondSlotOffersOnlyCreaturesOutsideTheCastersControl()
    {
        using var game = new TestGame(carol: new());
        var dealer = (Permanent)game.Place(game.Carol, "Rumbling Baloth");
        var recipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var otherRecipient = (Permanent)game.Place(game.Alice, "Giant Spider");
        game.Place(game.Bob, "Liliana of the Veil");
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
        await ScenarioKit.Cast(game, game.Carol, RamThrough, "{1}{G}", dealer, recipient);

        Assert.Collection(game.Script(game.Carol).TargetRequestsSeen,
            first => Assert.Same(dealer, Assert.Single(first.LegalCandidates)),
            second =>
            {
                Assert.Equal("target creature you don't control (takes the damage)", second.Description);
                Assert.Equal(2, second.LegalCandidates.Count);
                Assert.Contains(recipient, second.LegalCandidates);
                Assert.Contains(otherRecipient, second.LegalCandidates);
            });
        await game.ResolveAsync();
        Assert.Equal((20, 18, 20), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Theory]
    [InlineData(false, false, 18)]
    [InlineData(true, false, 20)]
    [InlineData(false, true, 20)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Excess)]
    public async Task ExcessFollowsTheCurrentControllerWhenBothTargetsRemainLegal(bool stealDealer, bool removeTrample, int life)
    {
        using var game = new TestGame(carol: new());
        var dealer = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var recipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var trample = AbilityEffects.Grant(dealer, "Trample");
        game.Services.Effects.Register(trample);
        await ScenarioKit.Cast(game, game.Alice, RamThrough, "{1}{G}", dealer, recipient);
        game.Services.Effects.Register(ControlEffects.Gain(recipient, game.Carol));
        if (stealDealer) game.Services.Effects.Register(ControlEffects.Gain(dealer, game.Bob));
        if (removeTrample) game.Services.Effects.Unregister(trample);

        await game.ResolveAsync();

        Assert.Equal((20, 20, life), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
        Assert.Equal(stealDealer ? ZoneType.Battlefield : ZoneType.Graveyard, recipient.Zone);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Excess)]
    public async Task ExcessIsFixedBeforePreventionAndLifeGainUsesActualDamage()
    {
        using var game = new TestGame();
        var dealer = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var recipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(recipient, 2));
        var hits = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, game.Alice, RamThrough, "{1}{G}", dealer, recipient);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(dealer, hit.SourceCard);
        Assert.Same(game.Bob, hit.TargetPlayer);
        Assert.Equal(2, hit.Amount);
        Assert.Equal((22, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(ZoneType.Battlefield, recipient.Zone);
        Assert.Equal(0, recipient.MarkedDamage);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Excess)]
    public async Task ASpellCopyUsesItsOwnTwoTargetsAndTheirCurrentCharacteristics()
    {
        using var game = new TestGame();
        var originalDealer = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var originalRecipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var copyDealer = Body(game, game.Bob, "Forest", 3, 7);
        var copyRecipient = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(originalDealer, "Trample"));
        game.Services.Effects.Register(AbilityEffects.Grant(copyDealer, "Trample"));
        await ScenarioKit.Cast(game, game.Alice, RamThrough, "{1}{G}", originalDealer, originalRecipient);
        game.Script(game.Bob).QueueTargets([copyDealer]);
        game.Script(game.Bob).QueueTargets([copyRecipient]);
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            AgentDecisions.Of(game.Script(game.Bob)), game.Context(game.Bob), game.Bob);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        Assert.Equal((19, 18), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(4, hits.Count);
        CheckHit(Assert.Single(hits, hit => ReferenceEquals(hit.TargetCard, originalRecipient)), originalDealer, originalRecipient, 2);
        CheckHit(Assert.Single(hits, hit => ReferenceEquals(hit.TargetCard, copyRecipient)), copyDealer, copyRecipient, 2);
        Assert.Same(originalDealer, Assert.Single(hits, hit => ReferenceEquals(hit.TargetPlayer, game.Bob)).SourceCard);
        Assert.Same(copyDealer, Assert.Single(hits, hit => ReferenceEquals(hit.TargetPlayer, game.Alice)).SourceCard);
    }
}
