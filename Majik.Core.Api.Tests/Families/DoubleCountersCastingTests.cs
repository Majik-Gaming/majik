using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class DoubleCountersCastingTests
{
    private const string Targeted = "Double the number of each kind of counter on target creature you control.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsCastThePlainSpellOnlyWhenItsTargetGains(bool client, bool worthwhile)
    {
        const string name = "Counter Fixture";
        var row = new CardEntity { Name = name, TypeLine = "Sorcery", OracleText = Targeted, ManaCost = "{G}" };
        var family = new InstructionSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, Targeted));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Sorcery(name, "{G}").WithSpell(spell).Build();

        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var you = game.Alice;
        game.SetTurn(you);
        var bad = (Permanent)game.Place(you, "Hill Giant");
        var good = (Permanent)game.Place(you, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            CountersService.Add(bad, CounterType.Stun, 2);
            if (worthwhile)
            {
                CountersService.Add(good, CounterType.PlusOnePlusOne, 2);
                CountersService.Add(good, CounterType.Stun, 1);
            }
        }

        var card = game.Place(you, (Card)DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var agent = InstallBot(game, client);
        game.Place(you, "Forest");
        var action = await agent.ChoosePriorityActionAsync(game.Context(you));

        if (!worthwhile)
        {
            Assert.IsNotType<PriorityAction.CastSpell>(action);
            return;
        }

        Assert.Same(card, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        Assert.Same(good, Assert.Single(Assert.IsType<StackSpell>(game.Services.Stack.Top).ChosenTargets));
        await game.ResolveAsync();
        Assert.Equal(4, good.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, bad.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    [InlineData(true, 4)]
    public async Task BothBotsChooseBetweenDoublingAndDrawing(bool client, int initial)
    {
        const string name = "Modal Counter Fixture";
        const string text = "Choose one —\n• Draw a card.\n• " + Targeted;
        var row = new CardEntity { Name = name, TypeLine = "Sorcery", OracleText = text, ManaCost = "{G}" };
        var family = new ModalSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, PrintedLines.Of(row).Single(line => line.Number == 1)));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Sorcery(name, "{G}").WithSpell(spell).Build();

        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var you = game.Alice;
        game.SetTurn(you);
        var bad = (Permanent)game.Place(you, "Hill Giant");
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            CountersService.Add(bad, CounterType.Stun, 2);
            CountersService.Add(target, CounterType.PlusOnePlusOne, initial);
        }
        var card = game.Place(you, (Card)DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var agent = InstallBot(game, client);
        game.Place(you, "Forest");
        var draws = game.Record<CardDrawnEvent>();

        var action = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(card, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(initial * 2, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, bad.Counters.Count(CounterType.Stun));
        Assert.Equal(initial == 0 ? 1 : 0, draws.Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    [InlineData(true, 4)]
    public async Task BothBotsPayTheKickerOnlyWhenItAddsAUsefulDoubling(bool client, int initial)
    {
        var spell = new SpellDef(Seq.Of(Majik.Core.Targeting.TargetSpec.CreaturePermanent),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(1)), new EffectDef.DoubleCounters(new Affected.Target(0)))));
        var definition = CardDefinition.Sorcery("Kicked Counter Fixture", "{G}").WithAbility(new KickerDef("{1}"))
            .WithSpell(new SpellDef(default, new EffectDef.Draw(QuantityDef.Of(1)), spell)).Build();

        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        using (game.Game.EnterScope()) CountersService.Add(target, CounterType.PlusOnePlusOne, initial);
        var card = game.Place(you, (Card)DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var agent = InstallBot(game, client);
        game.Place(you, "Forest");
        game.Place(you, "Forest");

        var action = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(card, action.Card);
        Assert.Equal(initial > 0, action.AdditionalCosts?.OfType<KickerAdditionalCost>().Any() == true);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(initial * 2, target.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task HeuristicBotLeavesBattlewingMysticsAdditionalCostsUnset()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Island");
        game.Place(you, "Island");
        game.Place(you, "Mountain");
        var card = game.Place(you, "Battlewing Mystic", ZoneType.Hand);
        var agent = InstallBot(game, client: false);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        Assert.Same(card, cast.Card);
        Assert.Null(cast.AdditionalCosts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepDeepglowSkateOffTheirOwnSiege(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        game.Script(you).QueueChoice(_ => [game.Bob]);
        var siege = await game.EnterAsync(you, new Battle("Siege fixture", "{2}{R}", 5, subtypes: [CardSubtype.Siege]));
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        using (game.Game.EnterScope()) CountersService.Add(creature, CounterType.PlusOnePlusOne);
        InstallBot(game, client);

        await game.EnterAsync(you, "Deepglow Skate");
        await game.ResolveAsync();

        Assert.Equal(2, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(5, siege.Counters.Count(CounterType.Defense));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TheNextInstructionReadsTheCountersAfterPlacement(int seats)
    {
        const string name = "Growth Curve";
        const string text = "Put a +1/+1 counter on target creature you control, then double the number of +1/+1 counters on that creature.";
        var row = new CardEntity { Name = name, TypeLine = "Sorcery", OracleText = text, ManaCost = "{G}" };
        var family = new InstructionSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, PrintedLines.Of(row).Single(line => line.Number == 1)));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.Single(spell.Targets);
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, you, "Vorinclex, Monstrous Raider");
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        game.Place(you, "Forest");
        game.Place(you, "Island");

        Assert.True(await game.CastAsync(you, card, creature));
        await game.ResolveAsync();

        Assert.Equal(6, creature.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static IPlayerAgent InstallBot(TestGame game, bool client)
    {
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
