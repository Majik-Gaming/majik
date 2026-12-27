using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LesserSharedTypeCastInAGameTests
{
    [Fact]
    public async Task AKindredSorceryCanOfferAKindredInstantButNoOrdinaryInstant()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        var ordinary = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var kindred = CastSpells.Hold(game, you, new("{R}", CardType.Instant, [CardSubtype.Goblin], Also: CardType.Kindred));
        var rite = CastSpells.Hold(game, you, new("{2}{R}", CardType.Sorcery, [CardSubtype.Goblin], Also: CardType.Kindred));
        game.Script(you).QueueFromHand(cards =>
        {
            Assert.Same(kindred, Assert.Single(cards));
            return kindred;
        });

        await CastSpells.Cast(game, you, rite);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, kindred.Zone);
        Assert.Equal(ZoneType.Hand, ordinary.Zone);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Fact]
    public async Task OnlyTheLegalHalfOfASplitCardCanBeCastForFree()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        var relic = game.Place(game.Bob, "Sol Ring");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        var split = game.Place(you, "Wear // Tear", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueFromHand(cards => Assert.Single(cards));
        await Cast(game, you, "Lightning Strike", game.Bob);
        game.Script(you).QueueTargets([enchantment]);
        await game.ResolveAsync();

        Assert.Single(casts, cast => ReferenceEquals(cast.Spell.Card, split));
        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
        Assert.Equal(ZoneType.Battlefield, relic.Zone);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTriggerCountsAnnouncedXAndTheWaivedCostFixesXAtZero(bool announceX)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        var variableDefinition = CardDefinition.Sorcery("X damage fixture", "{X}{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.AnyTarget()),
                new EffectDef.DealDamage(new Affected.Target(0), QuantityDef.AnnouncedX))).Build();
        var variable = game.Place(you, DefinitionBuild.Build(variableDefinition, you), ZoneType.Hand);
        var fixedSpell = game.Place(you, announceX ? "Lava Spike" : "Divination", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        if (announceX)
        {
            game.AddMana(you, "3R");
            game.Script(you).QueueX(3);
            Assert.True(await game.CastAsync(you, variable, game.Bob));
            game.Script(you).QueueFromHand(cards => Assert.Single(cards));
        }
        else
        {
            game.Place(you, "Island", ZoneType.Library);
            game.Place(you, "Island", ZoneType.Library);
            game.AddMana(you, "2U");
            Assert.True(await game.CastAsync(you, fixedSpell));
            game.Script(you).QueueFromHand(cards => Assert.Single(cards));
        }
        game.Script(you).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        Assert.Equal(2, casts.Count);
        var withX = Assert.Single(casts, cast => ReferenceEquals(cast.Spell.Card, variable));
        Assert.Equal(announceX ? 3 : 0, withX.Spell.ChosenX);
        Assert.Equal(announceX ? 14 : 20, game.Bob.LifeTotal);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AZeroCeilingOrACastRestrictionLeavesNoOffer(bool restricted)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        if (restricted) game.Place(game.Bob, "Void Winnower");
        var cast = CastSpells.Hold(game, you, new(restricted ? "{2}{R}" : "{0}", CardType.Instant, []));
        var cheaperOrEqual = CastSpells.Hold(game, you, new("{0}", CardType.Instant, []));
        var log = new DecisionLog();
        log.Attach(game.Game);
        await CastSpells.Cast(game, you, cast);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, cheaperOrEqual.Zone);
        Assert.DoesNotContain(log.Entries, entry => entry.Decision.Context.Casting is not null);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequiredAdditionalCostsStillDetermineWhetherACastIsOffered(bool hasCreature)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, Baral);
        var creature = hasCreature ? game.Place(you, "Grizzly Bears") : null;
        var fling = game.Place(you, "Fling", ZoneType.Hand);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueFromHand(_ =>
        {
            Assert.True(hasCreature);
            return fling;
        });
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        game.Leave(source, ZoneType.Exile);
        game.Script(you).QueueTargets([game.Bob]);
        if (creature is not null) game.Script(you).QueueFromBattlefield(creature);
        await game.ResolveAsync();

        Assert.Equal(hasCreature ? ZoneType.Graveyard : ZoneType.Hand, fling.Zone);
        Assert.Equal(hasCreature ? 0 : 1, you.Zones.Battlefield.CardsView.Count(card => card.Name == Token));
        Assert.Equal(hasCreature ? 1 : 0, log.Entries.Count(entry =>
            entry.Decision is ChooseOne<ICard> { Context: { Reason: DecisionReason.FromHand, Casting: not null } }));
        if (creature is not null) Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsCompareRemovingAnOpposingCreatureWithMakingTheToken(bool fullBot, bool opposingCreature)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        var removal = game.Place(you, "Doom Blade", ZoneType.Hand);
        var bear = opposingCreature ? game.Place(game.Bob, "Grizzly Bears") : null;
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        game.SetAgent(you, fullBot ? new BotPlayerAgent(you, new BotConfig("Midrange", RandomSeed: 29)) : new HeuristicBotAgent());
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(opposingCreature ? ZoneType.Graveyard : ZoneType.Hand, removal.Zone);
        Assert.Equal(opposingCreature ? 0 : 1, you.Zones.Battlefield.CardsView.Count(card => card.Name == Token));
        if (bear is not null) Assert.Equal(ZoneType.Graveyard, bear.Zone);
    }

    // An effect the bots' judge has no value for is not worth less than the token: the spell was free and worth casting.
    [Theory]
    [InlineData(false, "Rampant Growth")]
    [InlineData(true, "Rampant Growth")]
    [InlineData(false, "Deep Analysis")]
    [InlineData(true, "Deep Analysis")]
    public async Task BothBotsCastAFreeSpellWhoseEffectTheirJudgeDoesNotRead(bool fullBot, string held)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        for (var i = 0; i < 10; i++) game.Place(you, "Forest", ZoneType.Library);
        var spell = game.Place(you, held, ZoneType.Hand);
        await Cast(game, you, "Hour of Reckoning");
        game.SetAgent(you, fullBot ? new BotPlayerAgent(you, new BotConfig("Midrange", RandomSeed: 29)) : new HeuristicBotAgent());
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }
}
