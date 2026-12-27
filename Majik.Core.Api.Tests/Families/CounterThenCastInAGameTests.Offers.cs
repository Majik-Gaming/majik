using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CounterThenCastInAGameTests
{
    [Theory, InlineData("decline"), InlineData("redirect"), InlineData("return"), InlineData("stale answer")]
    [SecondEffectCase]
    public async Task OnlyTheExactExiledCardCanBeOfferedAndCast(string change)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));
        var before = card.Ref;
        var counters = game.Record<SpellCounteredEvent>();
        var casts = game.Record<SpellCastEvent>();
        var script = game.Script(game.Alice);
        using var scope = game.Game.EnterScope();
        if (change == "redirect")
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == card && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Exile,
                (move, _) => move with { ToZone = ZoneType.Hand }));
        if (change == "return")
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.Card == card && move is { FromZone: ZoneType.Stack, ToZone: ZoneType.Exile }) ReturnToExile();
            });
        var offered = 0;
        script.OtherOptionalAnswer = () =>
        {
            offered++;
            if (change == "stale answer") ReturnToExile();
            return change != "decline";
        };
        await CounterAbilityGame.ResolveTop(game);

        Assert.Single(counters);
        Assert.Empty(casts);
        Assert.Equal(change is "decline" or "stale answer" ? 1 : 0, offered);
        Assert.Equal(change == "redirect" ? ZoneType.Hand : ZoneType.Exile, card.Zone);
        Assert.NotEqual(before, card.Ref);
        Assert.Same(game.Bob, card.Owner);

        void ReturnToExile()
        {
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Hand, game.Bob);
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile, game.Bob);
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task NeitherAnUncounterableSpellNorACounteredCopyOffersACard(bool copy)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var name = copy ? "Shock" : "Carnage Tyrant";
        var card = await ScenarioKit.Cast(game, game.Bob, name, copy ? "R" : "4GG", copy ? [game.Alice] : []);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        if (copy)
        {
            await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", original);
            game.Script(game.Bob).QueueTargets([game.Alice]);
            await CounterAbilityGame.ResolveTop(game);
            Assert.True(Assert.IsType<Spell>(game.Services.Stack.Top).IsCopy);
        }
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));
        await CounterAbilityGame.ResolveTop(game);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Same(original, Assert.Single(game.Services.Stack.GetAll()));
        Assert.Equal(ZoneType.Stack, card.Zone);
    }

    [Theory, InlineData(false), InlineData(true)]
    [SecondEffectCase]
    public async Task TheNewCastStillPaysTheTax(bool pay)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));
        game.Place(game.Bob, "Sphere of Resistance");
        var petal = game.Place(game.Alice, "Lotus Petal");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueMana(request => pay ? request.AnswerFrom([petal]) : PaymentAnswer.Cancelled);
        await CounterAbilityGame.ResolveTop(game);

        if (pay)
        {
            var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
            Assert.Same(card, cast.Card);
            Assert.Equal(1, cast.ManaSpent.Total);
        }
        else
        {
            Assert.Null(game.Services.Stack.Top);
            Assert.Equal(ZoneType.Exile, card.Zone);
        }
    }

    [Fact]
    public async Task TheExistingCastingRestrictionCanRuleOutTheOffer()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));
        game.Place(game.Bob, "Drannith Magistrate");
        var casts = game.Record<SpellCastEvent>();
        await CounterAbilityGame.ResolveTop(game);
        Assert.Empty(casts);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task TheNewCastAnnouncesZeroForX()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Stonecoil Serpent", ZoneType.Hand);
        var original = await ScenarioKit.CastForX(game, game.Bob, card, 3, "CCC");
        await CastSource(game, original);
        game.Script(game.Alice).QueueYesNo(true);
        await CounterAbilityGame.ResolveTop(game);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, cast.Card);
        Assert.Equal(0, cast.ChosenX);
        Assert.Equal(0, cast.ManaSpent.Total);
    }

    [Fact]
    public async Task ACopyOfTheSelectedInstructionCountersItsOwnTarget()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Bob;
        game.SetTurn(foe);
        var first = await ScenarioKit.Cast(game, foe, "Dark Ritual", "B");
        var firstSpell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var second = await ScenarioKit.Cast(game, foe, "Dark Ritual", "B");
        var secondSpell = Assert.IsType<Spell>(game.Services.Stack.Top);

        // The copy path takes an announced mode. Exercise the printed instruction with its announced target there.
        var printed = TriggeredLineFamily.PrintedFrame(Dragon, 3).Value;
        var modal = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Counter and cast", printed.Targets, printed.Effect),
            new ModeDef("Gain 1 life", default, new EffectDef.GainLife(QuantityDef.Of(1)))));
        var def = CardDefinition.Creature("Fixture modal entrant", "{1}", 2, 2).WithKeyword("Flash")
            .WithAbility(new TriggeredAbilityDef(printed.When, modal)).Build();
        var source = game.Place(you, (Card)DefinitionBuild.Build(def, you), ZoneType.Hand);
        game.AddMana(you, "1");
        Assert.True(await game.CastAsync(you, source));
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets([firstSpell]);
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.PutPending(game, you);

        using var scope = game.Game.EnterScope();
        var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        game.Script(you).QueueTargets([secondSpell]);
        await OntoTheStack.CopyTriggeredModeAsync(game.Services.Stack, entry, you, game.Services.EventBus,
            game.Context(you), AgentDecisions.Of(game.Script(you)));
        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueYesNo(true);
        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(ZoneType.Stack, first.Zone);
        await CounterAbilityGame.ResolveTop(game);
        Assert.Same(first, Assert.IsType<Spell>(game.Services.Stack.Top).Card);
    }

    [Fact]
    public async Task AnAnnouncementOffersAllFortySpellsAndAStaleTargetGivesNoOffer()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        for (var i = 0; i < 40; i++) await ScenarioKit.Cast(game, game.Bob, "Dark Ritual", "B");
        var target = Assert.IsType<Spell>(game.Services.Stack.Top);
        await CastSource(game, target);
        Assert.Equal(40, game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Count);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", target);
        await CounterAbilityGame.ResolveTop(game);
        await CounterAbilityGame.ResolveTop(game);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(ZoneType.Graveyard, target.Card.Zone);
        Assert.Equal(39, game.Services.Stack.GetAll().Count);
    }
}
