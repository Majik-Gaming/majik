using Majik.Core.Domain.DomainEvents;
using Majik.Core.Decisions;
using Majik.Core.Services;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Definitions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ObjectAmountGames
{
    [Theory]
    [InlineData(2, 4, false, 4)]
    [InlineData(4, 4, true, 4)]
    [InlineData(2, -2, true, 0)]
    public async Task SpikeshotElderReadsTheOriginalSourceAtResolution(int seats, int power, bool blink, int damage)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Spikeshot Elder")!;
        var family = new TargetedDamageActivationFamily();
        var reading = family.Read(row, row.OracleText!);
        Assert.NotNull(reading);
        Assert.Equal(row.OracleText, family.TryRender(reading));

        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var definition = CardDefinition.Creature(row.Name, "{R}", 1, 1).WithAbility(family.From(reading)!).Build();
        var elder = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        ManaPayment.Add(game, game.Alice, ManaPayment.Pay("{1}{R}{R}", 0, 0).Units);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(elder.Abilities.OfType<ActivatedAbility>())));
        game.Services.Effects.Register(PtEffects.BecomesPt(elder, power, 4));
        if (blink)
        {
            game.Leave(elder, ZoneType.Exile);
            game.Enter(game.Alice, elder);
        }

        await game.ResolveAsync();
        Assert.Equal(20 - damage, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlingAndItsCopyUseTheSacrificeReceiptAfterTheCardReturns(bool copy)
    {
        using var game = copy ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.BecomesPt(fodder, 5, 5));
        var old = fodder.Ref;
        game.Script(game.Alice).QueueChoice(_ => [fodder]);
        var hits = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Fling", "{1}{R}", game.Bob);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        game.Enter(game.Alice, fodder);
        Assert.NotEqual(old, fodder.Ref);
        Assert.Equal(2, fodder.GetEffectivePower());
        if (copy)
        {
            game.Script(game.Alice).QueueTargets([game.Carol]);
            await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
                AgentDecisions.Of(game.Script(game.Alice)), game.Context(game.Alice), game.Alice);
        }
        await game.ResolveAsync();
        Assert.Equal(15, game.Bob.LifeTotal);
        if (copy) Assert.Equal(15, game.Carol.LifeTotal);
        Assert.Equal(copy ? 2 : 1, hits.Count);
        Assert.All(hits, hit => Assert.Equal(5, hit.Amount));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CreaturesThatDieTogetherEachDealDamageWithTheirOwnLastPower(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var vengeance = game.Place(game.Alice, "Stalking Vengeance");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Services.Effects.Register(PtEffects.BecomesPt(first, 4, 2));
        game.Services.Effects.Register(AbilityEffects.Grant(first, "Lifelink"));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var hits = game.Record<DamageDealtEvent>();

        using (game.Game.EnterScope())
        {
            var context = ResolutionContext.For(game.Alice, null, game.Context(game.Alice), chosenTargets: null);
            await game.Services.Zones.MoveCardsToAsync(
                [new ZoneMove(first, ZoneType.Graveyard), new ZoneMove(second, ZoneType.Graveyard),
                    new ZoneMove(vengeance, ZoneType.Graveyard)], context);
        }
        await game.ResolveAsync();

        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, hit => hit.SourceCard == first && hit.TargetPlayer == game.Bob && hit.Amount == 4);
        Assert.Contains(hits, hit => hit.SourceCard == second && hit.TargetPlayer == game.Bob && hit.Amount == 3);
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Equal(13, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEnteringCreatureSuppliesTheNumberWhileTheSourceDealsDamage(int seats)
    {
        const string head = "Whenever another creature you control enters";
        const string words = "this creature deals damage equal to that creature's power to any target";
        var frame = TriggerProductGame.Frame(head, words);
        Assert.True(TriggerProductGame.Allowed(frame));
        Assert.False(TriggerProductGame.Allowed("At the beginning of your upkeep", words));
        Assert.False(TriggerProductGame.Allowed(head, words + " and you gain 1 life"));
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var card = CardDefinition.Creature("Entry Damage Witness", "", 1, 4).WithAbility(frame)
            .WithKeyword("Lifelink").Build();
        var source = game.Place(game.Alice, DefinitionBuild.Build(card, game.Alice));
        var entrant = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Enter(game.Alice, entrant);
        game.Services.Effects.Register(PtEffects.BecomesPt(entrant, 5, 5));

        await game.ResolveAsync();

        Assert.Equal(5, Assert.Single(hits).Amount);
        Assert.Same(source, hits[0].SourceCard);
        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ATemporaryBonusKeepsTheValueReadOnResolution()
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Rush of Blood", "{2}{R}", creature);
        var beforeResolution = PtEffects.BecomesPt(creature, 4, 4);
        game.Services.Effects.Register(beforeResolution);
        await game.ResolveAsync();
        Assert.Equal(8, creature.GetEffectivePower());
        game.Services.Effects.Unregister(beforeResolution);
        Assert.Equal(6, creature.GetEffectivePower());
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    public async Task GreatDefenderReadsZeroForAFaceDownCreature(bool faceDown, int toughness)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Great Defender", "{W}", creature);
        if (faceDown) creature.MarkFaceDown();
        await game.ResolveAsync();
        Assert.Equal(toughness, creature.GetEffectiveToughness());
    }
}
