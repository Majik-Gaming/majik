using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticBearerInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsWaitUntilTheyCanSurviveTheCountedEntryDraw(bool client)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]), new TestSeat(), new TestSeat(), dave: new TestSeat());
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bear, 1, 1));
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Duskana, the Rage Mother", ZoneType.Hand);
        game.AddMana(game.Alice, "CCRGW");
        var bot = AttachmentBot(game, client);
        game.SetAgent(game.Alice, bot);
        Assert.False(CastJudge.WouldCast(game.Context(game.Alice), source));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        Assert.True(CastJudge.WouldCast(game.Context(game.Alice), source));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.True(source.IsPresentOnBattlefield);
        Assert.Equal(1, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData("Sea Legs", "U", false, false)]
    [InlineData("Sea Legs", "U", true, false)]
    [InlineData("Akki War Paint", "R", false, true)]
    [InlineData("Akki War Paint", "R", true, true)]
    [InlineData("Edge of the Divinity", "W", false, false)]
    [InlineData("Edge of the Divinity", "W", true, false)]
    [InlineData("Gift of Fangs", "B", false, false)]
    [InlineData("Gift of Fangs", "B", true, false)]
    public async Task BothBotsHoldAnAuraThatHelpsNoBearerOfTheirs(string name, string mana, bool client, bool artifact)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        if (artifact) ((Permanent)game.Place(game.Alice, "Mind Stone")).Tap();
        else game.Place(game.Alice, new Creature("Own", "{1}", 3, 5));
        Build(game, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var action = await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().BeOfType<PriorityAction.PassAction>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldTheCloakWhileTheirCreatureIsTapped(bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var own = game.Place(game.Alice, new Creature("Own", "{1}", 3, 5));
        own.Tap();
        Build(game, "Spectral Cloak", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UU");
        (await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.PassAction>();
        own.Untap();
        (await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>();
    }

    [Theory]
    [InlineData("Tahngarth's Rage", "R", false)]
    [InlineData("Tahngarth's Rage", "R", true)]
    [InlineData("Patriarch's Desire", "3B", false)]
    [InlineData("Patriarch's Desire", "3B", true)]
    public async Task NeitherBotStrengthensAnOpposingCreatureThatLives(string name, string mana, bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var foe = game.Place(game.Bob, new Creature("Foe", "{1}", 4, 6));
        Build(game, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana.Replace("3", "CCC", StringComparison.Ordinal));
        (await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.PassAction>();
        var frail = game.Place(game.Bob, new Creature("Frail", "{1}", 4, 1));
        var cast = (await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>().Subject;
        game.SetAgent(game.Alice, AttachmentBot(game, client));
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        frail.Zone.Should().Be(ZoneType.Graveyard);
        foe.GetEffectivePower().Should().Be(4);
    }

    [Theory]
    [InlineData("Hope Against Hope", "WCC", false)]
    [InlineData("Hope Against Hope", "WCC", true)]
    [InlineData("Black Scarab", "W", false)]
    [InlineData("Black Scarab", "W", true)]
    [InlineData("Gift of Wrath", "RCCC", false)]
    [InlineData("Gift of Wrath", "RCCC", true)]
    [InlineData("Tahngarth's Rage", "R", false)]
    [InlineData("Tahngarth's Rage", "R", true)]
    [InlineData("Predator's Gambit", "B", false)]
    [InlineData("Predator's Gambit", "B", true)]
    public async Task BothBotsStillEnchantTheirOwnCreature(string name, string mana, bool client)
    {
        using var game = Table(2);
        var own = game.Place(game.Alice, new Creature("Own", "{1}", 3, 4));
        own.ClearSummoningSickness();
        var foe = game.Place(game.Bob, new Creature("Foe", "{1}", 4, 6, subtypes: [CardSubtype.Human]));
        using var scope = game.Game.EnterScope();
        var aura = Build(game, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var bot = AttachmentBot(game, client);
        var cast = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>().Subject;
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(own);
    }

    [Theory]
    [InlineData("Almost Perfect", "CCCCGW", false)]
    [InlineData("Almost Perfect", "CCCCGW", true)]
    [InlineData("Eye of Nidhogg", "CCB", false)]
    [InlineData("Eye of Nidhogg", "CCB", true)]
    [InlineData("Illusory Wrappings", "CCU", false)]
    [InlineData("Illusory Wrappings", "CCU", true)]
    public async Task BothBotsPreferTheCreatureMostChangedByTheNewBaseSize(string name, string mana, bool client)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var gift = name is "Almost Perfect" or "Eye of Nidhogg";
        var controller = gift ? game.Alice : game.Bob;
        var (samePower, sameToughness) = name switch
        {
            "Almost Perfect" => (9, 10),
            "Eye of Nidhogg" => (4, 2),
            _ => (0, 2),
        };
        game.Place(controller, new Creature("Same size", "{1}", samePower, sameToughness));
        var changed = game.Place(controller, new Creature("Different size", "{1}", gift ? 1 : 7, gift ? 1 : 7));
        game.Place(gift ? game.Bob : game.Alice, new Creature("Other side", "{1}", 4, 4));
        var aura = Build(game, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var bot = AttachmentBot(game, client);
        var cast = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>().Subject;
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(changed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastHumilityWhenItTakesMoreThanItCosts(bool client)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var own = game.Place(game.Alice, new Creature("Own", "{1}", 4, 4));
        var small = game.Place(game.Bob, new Creature("Small", "{1}", 1, 1));
        var humility = Build(game, "Humility", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CCWW");
        var bot = AttachmentBot(game, client);
        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.PassAction>();

        game.Leave(small, ZoneType.Exile);
        var threat = game.Place(game.Bob, new Creature("Threat", "{1}", 8, 8));
        var cast = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().BeOfType<PriorityAction.CastSpell>().Subject;
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        humility.Zone.Should().Be(ZoneType.Battlefield);
        own.GetEffectivePower().Should().Be(1);
        threat.GetEffectivePower().Should().Be(1);
    }

    [Theory]
    [InlineData("Frogify", "CU", "Prodigal Pyromancer", false)]
    [InlineData("Frogify", "CU", "Prodigal Pyromancer", true)]
    [InlineData("Frogify", "CU", "Llanowar Elves", false)]
    [InlineData("Frogify", "CU", "Llanowar Elves", true)]
    [InlineData("Tightening Coils", "CU", "Craw Wurm", false)]
    [InlineData("Tightening Coils", "CU", "Craw Wurm", true)]
    [InlineData("Lignify", "CG", "Baneslayer Angel", false)]
    [InlineData("Lignify", "CG", "Baneslayer Angel", true)]
    [InlineData("Darksteel Mutation", "CW", "Baneslayer Angel", false)]
    [InlineData("Darksteel Mutation", "CW", "Baneslayer Angel", true)]
    [InlineData("Utter Insignificance", "CCU", "Baneslayer Angel", false)]
    [InlineData("Utter Insignificance", "CCU", "Baneslayer Angel", true)]
    public async Task BothBotsTakeTheMostFromAnOpposingCreature(string name, string mana, string victim, bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        game.Place(game.Alice, new Creature("Own", "{1}", 1, 1));
        // An activated ability is worth taking (CR 613.1f), and no power is lost below zero.
        game.Place(game.Bob, new Creature("Vanilla", "{1}", 1, 1));
        game.Place(game.Bob, "Storm Crow");
        if (victim is "Prodigal Pyromancer" or "Llanowar Elves") game.Leave(game.Bob.Zones.Battlefield.CardsView[^1], ZoneType.Exile);
        var chosen = game.Place(game.Bob, victim);
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var bot = AttachmentBot(game, client);
        var cast = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>().Subject;
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(chosen);
    }

    [Theory]
    [InlineData("Frogify", "CU", false)]
    [InlineData("Frogify", "CU", true)]
    [InlineData("Lignify", "CG", false)]
    [InlineData("Lignify", "CG", true)]
    [InlineData("Reduce in Stature", "CCU", false)]
    [InlineData("Reduce in Stature", "CCU", true)]
    [InlineData("Illusory Wrappings", "CCU", false)]
    [InlineData("Illusory Wrappings", "CCU", true)]
    public async Task NeitherBotTransformsItsOwnCreatureForNothing(string name, string mana, bool client)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        game.Place(game.Alice, new Creature("Own", "{1}", 1, 1));
        game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        (await AttachmentBot(game, client).ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.PassAction>();
    }

    [Theory]
    [InlineData("Colossus Hammer")]
    [InlineData("Angelic Armaments")]
    [InlineData("Raven Wings")]
    [InlineData("Silverskin Armor")]
    [InlineData("Warrior's Sword")]
    public async Task ATransformingEquipmentGoesToTheBestAttackerAndStays(string name)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        ((Permanent)game.Place(game.Alice, "Llanowar Elves")).ClearSummoningSickness();
        var best = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        best.ClearSummoningSickness();
        var equipment = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CCCCCCCC");
        var bot = AttachmentBot(game, client: true);
        var equip = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.ActivateAbility>().Subject;
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, equip)).Should().BeTrue();
        await game.ResolveAsync();
        equipment.AttachedTo.Should().BeSameAs(best);
        game.AddMana(game.Alice, "CCCCCCCC");
        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().NotBeOfType<PriorityAction.ActivateAbility>();
    }

    [Theory]
    [InlineData("Evil Presence", false)]
    [InlineData("Evil Presence", true)]
    [InlineData("Spreading Seas", false)]
    [InlineData("Spreading Seas", true)]
    [InlineData("Tainted Well", false)]
    [InlineData("Tainted Well", true)]
    [InlineData("Nylea's Presence", false)]
    [InlineData("Nylea's Presence", true)]
    public async Task AnAuraThatOnlyChangesALandKeepsItsOwnRanking(string name, bool client)
    {
        using var game = Table(2);
        var own = game.Place(game.Alice, "Forest");
        var foe = game.Place(game.Bob, "Forest");
        using var scope = game.Game.EnterScope();
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, name == "Nylea's Presence" ? "GC" : "UBCC");
        game.SetAgent(game.Alice, AttachmentBot(game, client));
        StaticBearerPolicy.Of(aura, game.Alice).Should().BeNull();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(aura, []))).Should().BeTrue();
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(name == "Nylea's Presence" ? own : foe);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachOfTwoEquipmentMovesOnceInFiveTurns(bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        game.Place(game.Alice, new Creature("One", "{1}", 3, 5));
        var other = game.Place(game.Alice, new Creature("Two", "{1}", 3, 5));
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.Abilities(AbilityChange.AddKeywords("First strike"))), Layer.Abilities, other));
        Build(game, "Jousting Lance");
        Build(game, "Tenza, Godo's Maul");
        var bot = AttachmentBot(game, client);
        game.SetAgent(game.Alice, bot);
        var activations = game.Record<AbilityActivatedEvent>();
        for (var turn = 1; turn <= 5; turn++)
        {
            game.SetTurn(game.Alice, turn: turn * 2 - 1);
            game.AddMana(game.Alice, "CCCC");
            for (var i = 0; i < 6; i++)
            {
                var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
                if (action is not PriorityAction.ActivateAbility) break;
                (await game.ActAsync(game.Alice, action)).Should().BeTrue();
                await game.ResolveAsync();
            }
        }
        activations.Count.Should().Be(2);
    }

    // The bigger body alone would keep it (3/3 against 2/2); the bonus the smaller one gets decides, once.
    [Theory]
    [InlineData("Silver-Inlaid Dagger", CardSubtype.Human, 1, false)]
    [InlineData("Silver-Inlaid Dagger", CardSubtype.Human, 1, true)]
    [InlineData("Silver-Inlaid Dagger", CardSubtype.Bear, 0, false)]
    [InlineData("Silver-Inlaid Dagger", CardSubtype.Bear, 0, true)]
    [InlineData("Butcher's Cleaver", CardSubtype.Human, 1, false)]
    [InlineData("Butcher's Cleaver", CardSubtype.Human, 1, true)]
    public async Task AnEquipmentMovesOnceToTheSmallerCreatureItsBonusNames(string name, CardSubtype subtype, int moves, bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var big = game.Place(game.Alice, new Creature("Big", "{1}", 3, 3));
        var small = game.Place(game.Alice, new Creature("Small", "{1}", 2, 2, subtypes: [subtype]));
        var equipment = Build(game, name);
        equipment.AttachTo(big);
        var bot = AttachmentBot(game, client);
        game.SetAgent(game.Alice, bot);
        var activations = game.Record<AbilityActivatedEvent>();
        for (var turn = 1; turn <= 4; turn++)
        {
            game.SetTurn(game.Alice, turn: turn * 2 - 1);
            game.AddMana(game.Alice, "CCCC");
            for (var i = 0; i < 4; i++)
            {
                var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
                if (action is not PriorityAction.ActivateAbility) break;
                (await game.ActAsync(game.Alice, action)).Should().BeTrue();
                await game.ResolveAsync();
            }
        }
        activations.Count.Should().Be(moves);
        equipment.AttachedTo.Should().BeSameAs(moves == 1 ? small : big);
    }

    [Theory]
    [InlineData("Gift of Fangs", "B", "Vampire", false)]
    [InlineData("Gift of Fangs", "B", "Vampire", true)]
    [InlineData("Gift of Fangs", "B", "FoeSmall", false)]
    [InlineData("Gift of Fangs", "B", "FoeSmall", true)]
    [InlineData("Clutch of Undeath", "BBCCC", "FoeBig", false)]
    [InlineData("Clutch of Undeath", "BBCCC", "FoeBig", true)]
    [InlineData("Shield of the Oversoul", "WCC", "OwnGreen", false)]
    [InlineData("Shield of the Oversoul", "WCC", "OwnGreen", true)]
    [InlineData("Phyrexian Boon", "BCC", "FoeSmall", false)]
    [InlineData("Phyrexian Boon", "BCC", "FoeSmall", true)]
    [InlineData("Akki War Paint", "R", "OwnBig", false)]
    [InlineData("Akki War Paint", "R", "OwnBig", true)]
    public async Task ARealCastTakesTheBearerTheScoreNames(string name, string mana, string wanted, bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        game.Place(game.Alice, new Creature("OwnBig", "{1}", 6, 7));
        game.Place(game.Alice, new Creature("OwnGreen", "{G}", 2, 3));
        game.Place(game.Bob, new Creature("FoeSmall", "{1}", 4, 2));
        game.Place(game.Bob, new Creature("FoeBig", "{1}", 6, 3));
        game.Place(game.Bob, new Creature("FoeGreen", "{G}", 7, 9));
        if (wanted == "Vampire")
        {
            game.Leave(game.Bob.Zones.Battlefield.CardsView.Single(c => c.Name == "FoeSmall"), ZoneType.Exile);
            game.Place(game.Alice, new Creature("Vampire", "{1}", 1, 3, subtypes: [CardSubtype.Vampire]));
        }
        var aura = Build(game, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var bot = AttachmentBot(game, client);
        game.SetAgent(game.Alice, bot);
        var chosen = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().BeOfType<PriorityAction.CastSpell>().Subject;
        (await game.ActAsync(game.Alice, chosen)).Should().BeTrue();
        await game.ResolveAsync();
        var onto = aura.AttachedTo?.Name ?? string.Join(",", game.Players.SelectMany(p => p.Zones.Graveyard.CardsView).Select(c => c.Name));
        onto.Should().Contain(wanted);
    }
}
