using Majik.Core.CardData;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ObjectAmountThreeSeatTests
{
    private const OpponentWordings AnOpponent = OpponentWordings.AnOpponent;
    private const OpponentWordings TargetOpponent = OpponentWordings.TargetOpponent;

    [Theory]
    [ThreeSeatCase("Quarrel", 1, AnOpponent, "1G")]
    [ThreeSeatCase("Rocky Rebuke", 1, AnOpponent, "1G")]
    [ThreeSeatCase("Tenderize", 1, AnOpponent, "1G")]
    public async Task CreatureYouControlHitsTheChosenOpponentsCreature(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var decoy = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var victim = (Permanent)game.Place(game.Carol, "Wall of Stone");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, card, [dealer, victim]));
        var offered = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        Assert.Equal(2, offered.Count);
        Assert.Contains(decoy, offered);
        Assert.Contains(victim, offered);
        await game.ResolveAsync();
        Assert.Equal((0, 2), (decoy.MarkedDamage, victim.MarkedDamage));
    }

    [Fact]
    [ThreeSeatProof("Sif's Spearmaster", 1, TargetOpponent)]
    public async Task SpearmasterOffersBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Sif's Spearmaster");
        source.ClearSummoningSickness();
        var power = source.GetEffectivePower();
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), game.Carol));
        Assert.Equal(2, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates.Count);
        await game.ResolveAsync();
        Assert.Equal((20, 20, 20 - power), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Final Strike", 2, TargetOpponent)]
    public async Task FinalStrikeHitsTheThirdSeatForThePaidPower()
    {
        using var game = new TestGame(carol: new());
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.BecomesPt(fodder, 5, 5));
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, "Final Strike", ZoneType.Hand);
        game.AddMana(game.Alice, "2BB");
        game.Script(game.Alice).QueueChoice(_ => [fodder]);
        Assert.True(await game.CastAsync(game.Alice, card, [game.Carol]));
        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, offered.Count);
        Assert.Contains(game.Bob, offered);
        Assert.Contains(game.Carol, offered);
        await game.ResolveAsync();
        Assert.Equal((20, 20, 15), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Theory]
    [ThreeSeatCase("Gleeful Arsonist", 1, AnOpponent, false)]
    [ThreeSeatCase("Kaervek the Merciless", 1, AnOpponent, true)]
    public async Task TheThirdSeatsCastFiresTheAbility(string name, bool choosesTarget)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var damage = choosesTarget ? 2 : source.GetEffectivePower();
        game.SetTurn(game.Carol);
        game.AddMana(game.Carol, "1U");
        var spell = game.Place(game.Carol, "Think Twice", ZoneType.Hand);
        if (choosesTarget) game.Script(game.Alice).QueueTargets([game.Carol]);
        Assert.True(await game.CastAsync(game.Carol, spell));
        await game.ResolveAsync();
        Assert.Equal((20, 20, 20 - damage), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Theory]
    [ThreeSeatCase("Goblin Fireleaper", 2, AnOpponent, false, false)]
    [ThreeSeatCase("Raffine's Silencer", 2, AnOpponent, true, false)]
    [ThreeSeatCase("Sharpshooter Elf", 3, AnOpponent, false, true)]
    public async Task TheTriggerCanChooseAThirdSeatsCreature(string name, bool shrinks, bool enters)
    {
        using var game = new TestGame(carol: new());
        var decoy = (Permanent)game.Place(game.Bob, "Wall of Air");
        var victim = (Permanent)game.Place(game.Carol, "Wall of Air");
        var own = (Permanent)game.Place(game.Alice, "Wall of Air");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([victim]);
        var source = enters ? (Permanent)await game.EnterAsync(game.Alice, name) : (Permanent)game.Place(game.Alice, name);
        var amount = source.GetEffectivePower();
        if (!enters) game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, offered.Count);
        Assert.Contains(victim, offered);
        Assert.Contains(decoy, offered);
        Assert.DoesNotContain(own, offered);
        if (shrinks) Assert.Equal(5 - amount, victim.GetEffectiveToughness());
        else
        {
            var hit = Assert.Single(hits);
            Assert.Same(victim, hit.TargetCard);
            Assert.Equal(amount, hit.Amount);
        }
        Assert.Equal((0, 5), (decoy.MarkedDamage, decoy.GetEffectiveToughness()));
    }

    [Fact]
    [ThreeSeatProof("Dina, Soul Steeper", 1, OpponentWordings.EachOpponent)]
    public async Task DinasLifeGainReachesBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Dina, Soul Steeper");
        game.Alice.GainLife(2);
        await game.ResolveAsync();
        Assert.Equal((22, 19, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }
}
