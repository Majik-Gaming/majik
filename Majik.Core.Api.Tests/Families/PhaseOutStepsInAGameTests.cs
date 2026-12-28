using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Phasing out as one step of several (CR 608.2c, 702.26b), and when a bot casts a spell that does it.</summary>
[WholeCards.OwnCardRows("When a bot casts or activates each card: held in quiet steps, used while a creature is threatened.")]
public sealed class PhaseOutStepsInAGameTests
{
    private const string Silent = "Renegade Silent";

    // No card prints these yet: a new one works by the readers it already has.
    [Theory]
    [InlineData(2, "Target creature phases out. Draw a card.", false)]
    [InlineData(4, "Target creature phases out. Draw a card.", false)]
    [InlineData(2, "Target creature phases out. Draw a card.", true)]
    [InlineData(4, "Target creature phases out. Draw a card.", true)]
    [InlineData(2, "Draw a card. Target creature phases out.", false)]
    [InlineData(4, "Draw a card. Target creature phases out.", true)]
    public async Task ASpellPhasesItsTargetOutBesideAnotherInstruction(int seats, string printed, bool targetLeaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var family = new OrderedStepsSpellFamily();
        var row = new CardEntity { Name = "Phasing fixture", TypeLine = "Instant", ManaCost = "{U}", OracleText = printed };
        var reading = family.Read(row, printed);
        Assert.NotNull(reading);
        Assert.Equal(printed, family.TryRender(reading));
        var definition = CardDefinition.Instant(row.Name, row.ManaCost).WithSpell(family.DefineSpell(reading)!).Build();
        var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var target = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var drawn = you.Zones.Library.GetCards().First();
        game.AddMana(you, "U");
        Assert.True(await game.CastAsync(you, card, target));
        if (targetLeaves) game.Leave(target, ZoneType.Hand);
        await game.ResolveAsync();

        // CR 608.2b: with its only target gone the spell does nothing at all.
        Assert.Equal(!targetLeaves, target.IsPhasedOut);
        Assert.Equal(targetLeaves ? ZoneType.Library : ZoneType.Hand, drawn.Zone);
    }

    // CR 608.2b: with its goad target gone the ability does nothing, so the Silent stays; with none chosen it still goes.
    [Theory]
    [InlineData(2, "chosen")]
    [InlineData(4, "chosen")]
    [InlineData(2, "none")]
    [InlineData(4, "none")]
    [InlineData(2, "leaves")]
    [InlineData(4, "leaves")]
    public async Task TheSilentGoadsGrowsAndPhasesOutUntilItsNextUntap(int seats, string choice)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var silent = (Permanent)game.Place(you, Silent);
        var mine = (Permanent)game.Place(you, "Hill Giant");
        var rival = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(rival, request.LegalCandidates);
            Assert.DoesNotContain(mine, request.LegalCandidates);
            return choice == "none" ? [] : [rival];
        };
        if (choice == "leaves")
            game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
            {
                game.Leave(rival, ZoneType.Hand);
                return PriorityAction.Pass;
            });
        game.SetTurn(you, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        var happens = choice != "leaves";
        Assert.Equal(happens, silent.IsPhasedOut);
        Assert.Equal(choice == "chosen", game.Game.IsGoadedBy(you, rival));
        Assert.Equal(happens ? 1 : 0, silent.Counters.Count(CounterType.PlusOnePlusOne));
        if (!happens) return;
        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Battlefield, silent.Zone);
        // It came back in the untap step, and its next end step took it away again with a second counter.
        Assert.True(silent.IsPhasedOut);
        Assert.Equal(2, silent.Counters.Count(CounterType.PlusOnePlusOne));
    }

    public static TheoryData<string, int, bool> Spells()
    {
        var data = new TheoryData<string, int, bool>();
        foreach (var name in new[] { "Clever Concealment", "Slip Out the Back", "Reality Ripple" })
            foreach (var seats in new[] { 2, 4 })
                foreach (var clientBot in new[] { false, true })
                    data.Add(name, seats, clientBot);
        return data;
    }

    // Phasing out in one's own upkeep only keeps the creature from attacking.
    [Theory]
    [MemberData(nameof(Spells))]
    public async Task ABotKeepsAPhasingSpellUntilItsCreatureIsThreatened(string name, int seats, bool clientBot)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Hill Giant");
        var spell = game.Place(you, name, ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, i % 2 == 0 ? "Plains" : "Island");
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        foreach (var (active, step) in new[] { (you, StepStateType.Upkeep), (you, StepStateType.PreCombatMain),
            (you, StepStateType.PostCombatMain), (game.Bob, StepStateType.Upkeep), (game.Bob, StepStateType.End) })
        {
            game.SetTurn(active, step);
            Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        }

        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        await ScenarioKit.Cast(game, game.Bob, "Wrath of God", "2WW");
        var answer = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, answer.Card);
        Assert.True(await game.ActAsync(you, answer));
        await game.ResolveAsync();
        Assert.True(creature.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    // The client's bot; the reference bot pays an activation only with mana already in its pool.
    [Theory]
    [InlineData("Blink Dog", 2)]
    [InlineData("Blink Dog", 4)]
    [InlineData("Rainbow Efreet", 2)]
    [InlineData("Vodalian Illusionist", 4)]
    [InlineData("Haystack", 2)]
    [InlineData("Robe of Stars", 4)]
    [InlineData("Vanishing", 2)]
    public async Task ABotKeepsAnActivationUntilItsCreatureIsThreatened(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        var creature = source.IsEffectivelyCreature() && name != "Vodalian Illusionist" ? source : (Permanent)game.Place(you, "Hill Giant");
        if (name is "Robe of Stars" or "Vanishing") source.AttachTo(creature);
        for (var i = 0; i < 4; i++) game.Place(you, i % 2 == 0 ? "Plains" : "Island");
        IPlayerAgent bot = BotSeat.Create(you, "Midrange", seed: 1);
        game.SetAgent(you, bot);
        source.ClearSummoningSickness();
        game.SetTurn(you, StepStateType.Upkeep);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        await ScenarioKit.Cast(game, game.Bob, "Wrath of God", "2WW");
        var answer = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.IsType<PriorityAction.ActivateAbility>(answer);
        Assert.True(await game.ActAsync(you, answer));
        await game.ResolveAsync();
        Assert.True(creature.IsPhasedOut);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }
}
