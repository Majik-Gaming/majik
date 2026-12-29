using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatCountedDamageTests
{
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;
    private const OpponentWordings Opponent = OpponentWordings.AnOpponent;
    private const OpponentWordings Each = OpponentWordings.EachOpponent;

    [Theory]
    [ThreeSeatCase("Cyclops Electromancer", 1, Opponent, "Shock", ZoneType.Graveyard, 1)]
    [ThreeSeatCase("Firefist Adept", 1, Opponent, "Prodigal Sorcerer", ZoneType.Battlefield, 2)]
    [ThreeSeatCase("Jet, Freedom Fighter", 1, Opponent, "Ornithopter", ZoneType.Battlefield, 3)]
    [ThreeSeatCase("Ossuary Rats", 1, Opponent, "Ornithopter", ZoneType.Graveyard, 1)]
    [ThreeSeatCase("Volley Veteran", 1, Opponent, "Goblin Sledder", ZoneType.Battlefield, 2)]
    [ThreeSeatCase("Warfire Javelineer", 1, Opponent, "Shock", ZoneType.Graveyard, 1)]
    [ThreeSeatCase("Warmaker Gunship", 1, Opponent, "Mind Stone", ZoneType.Battlefield, 2)]
    public async Task EnteringCanDamageTheThirdSeatsCreature(string name, string counted, ZoneType zone, int amount)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, counted, zone);
        game.Place(game.Alice, "Wall of Stone");
        var bobs = game.Place(game.Bob, "Wall of Stone");
        var carols = game.Place(game.Carol, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([carols]);
        game.Enter(game.Alice, name);
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo([bobs, carols]);
        var hit = hits.Should().ContainSingle().Which;
        hit.SourceCard!.Name.Should().Be(name);
        hit.TargetCard.Should().BeSameAs(carols);
        hit.Amount.Should().Be(amount);
    }

    [Fact, ThreeSeatProof("Voldaren Ambusher", 1, Opponent)]
    public async Task TheSecondSeatsLifeLossLetsTheTriggerDamageTheThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        var target = game.Place(game.Carol, "Wall of Stone");
        game.Place(game.Alice, "Voldaren Epicure");
        game.Bob.LoseLife(1);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        game.Enter(game.Alice, "Voldaren Ambusher");
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Which;
        hit.TargetCard.Should().BeSameAs(target);
        hit.Amount.Should().Be(2);
    }

    [Theory]
    [ThreeSeatCase("Gruesome Scourger", 1, Target, "Ornithopter", ZoneType.Battlefield, 2)]
    [ThreeSeatCase("Lotleth Giant", 1, Target, "Ornithopter", ZoneType.Graveyard, 1)]
    public async Task EnteringCanDamageTheThirdSeat(string name, string counted, ZoneType zone, int amount)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, counted, zone);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Enter(game.Alice, name);
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo([game.Bob, game.Carol]);
        var hit = hits.Should().ContainSingle().Which;
        hit.SourceCard!.Name.Should().Be(name);
        hit.TargetPlayer.Should().BeSameAs(game.Carol);
        hit.Amount.Should().Be(amount);
    }

    [Theory]
    [ThreeSeatCase("Dáin of the Ancient Halls", 2, Each, "Mountain")]
    [ThreeSeatCase("Eivor, Battle-Ready", 3, Each, "Bonesplitter")]
    public async Task AttackingDamagesBothOpponents(string name, string setup)
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]), carol: new());
        game.Place(game.Alice, setup);
        var source = (Creature)game.Place(game.Alice, name);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        var hits = game.Record<DamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        BothOpponents(game, name, 1, hits.Where(hit => hit.DamageType == DamageType.Ability));
    }

    [Fact, ThreeSeatProof("Meria's Outrider", 2, Each)]
    public async Task DomainEntryDamagesBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Sacred Foundry");
        var hits = game.Record<DamageDealtEvent>();
        game.Enter(game.Alice, "Meria's Outrider");
        await game.ResolveAsync();

        BothOpponents(game, "Meria's Outrider", 2, hits);
    }

    [Fact, ThreeSeatProof("Barret Wallace", 2, OpponentWordings.DefendingPlayer)]
    public async Task BarretCountsFriendlyEquippedCreaturesAndDamagesTheThirdSeat()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains"]), carol: new());
        var barret = (Creature)game.Place(game.Alice, "Barret Wallace");
        barret.ClearSummoningSickness();
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        var notCounted = (Permanent)game.Place(game.Bob, "Short Sword");
        var otherCreature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            equipment.AttachTo(barret);
            notCounted.AttachTo(otherCreature);
        }
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(barret, game.Carol)]));
        var hits = game.Record<DamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        var hit = hits.Should().ContainSingle(hit => hit.DamageType == DamageType.Ability).Which;
        hit.SourceCard.Should().BeSameAs(barret);
        hit.TargetPlayer.Should().BeSameAs(game.Carol);
        hit.Amount.Should().Be(1);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact, ThreeSeatProof("Stensia Banquet", 1, Target)]
    public async Task TheBanquetDamagesOnlyItsTargetBeforeTheDraw()
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Island"]), carol: new());
        game.Place(game.Alice, "Voldaren Epicure");
        var drawnAtLife = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => drawnAtLife.Add(game.Carol.LifeTotal));
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "2R");
        var card = game.Place(game.Alice, "Stensia Banquet", ZoneType.Hand);
        (await game.CastAsync(game.Alice, card, game.Carol)).Should().BeTrue();
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Which;
        hit.SourceCard.Should().BeSameAs(card);
        hit.TargetPlayer.Should().BeSameAs(game.Carol);
        hit.Amount.Should().Be(1);
        drawnAtLife.Should().Equal(19);
    }

    [Fact, ThreeSeatProof("Go Ninja Go", 1, Opponent, 2)]
    public async Task TheDamageModeCanTargetTheThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Craw Wurm");
        var bobs = game.Place(game.Bob, "Ghalta, Primal Hunger");
        var carols = game.Place(game.Carol, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        var spell = game.Place(game.Alice, "Go Ninja Go", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}{W}");
        game.Script(game.Alice).QueueModes(1);

        (await game.CastAsync(game.Alice, spell, carols)).Should().BeTrue(
            CardImplementation.RefusalOf(spell)?.Reason ?? string.Join(" / ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo([bobs, carols]);
        var hit = hits.Should().ContainSingle().Which;
        hit.TargetCard.Should().BeSameAs(carols);
        hit.Amount.Should().Be(6);
    }

    private static void BothOpponents(TestGame game, string name, int amount, IEnumerable<DamageDealtEvent> hits)
    {
        var abilityDamage = hits.ToArray();
        abilityDamage.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo([game.Bob, game.Carol]);
        abilityDamage.Should().OnlyContain(hit => hit.SourceCard!.Name == name && hit.Amount == amount);
    }
}
