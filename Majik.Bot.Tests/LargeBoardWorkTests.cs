using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

public sealed class LargeBoardWorkTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(800)]
    [InlineData(1600)]
    [InlineData(400, true)]
    [InlineData(800, true)]
    public async Task OneUpkeepResolutionWithTwoBots(int copies, bool conditionalStatic = false)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var source = (Permanent)game.Place(game.Alice, "Troubling Tribbles");
        var tokens = TokenFactory.CreateCopies(source, game.Alice, copies, game.Services.Zones);
        Assert.Equal(copies, tokens.Count);
        if (conditionalStatic)
        {
            var selector = Selector.Permanents(ObjectFilter.Is(CardType.Creature)
                & ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Forest)));
            var bonus = new AbilityDef.Static(ContinuousEffectDef.Of(selector, new LayerPart.PtModify(PtFormula.Of(1, 1))));
            var definition = CardDefinition.Creature("Conditional bonus", "{2}", 2, 2).WithAbility(bonus).Build();
            game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        }
        var agents = game.Players.ToDictionary(player => player,
            player => (IPlayerAgent)BotSeat.Create(player, "Large board", 1));
        var driver = game.Game.Drive(agents);
        using var run = driver.Open();
        driver.BeginStep(StepStateType.Upkeep);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, driver.ContextFor(game.Alice));
        Assert.Equal(copies + 1, game.Services.Stack.Count);

        var resolved = 0;
        var passes = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => resolved++);
        game.Services.EventBus.Subscribe<PriorityPassedEvent>(_ =>
        {
            // Leave the other firings in the priority windows up to the measurement boundary.
            if (resolved == 1 && ++passes == 2) game.Services.Stack.Clear();
        });
        var work = new EntryWork();
        game.Services.Effects.EntryWork = work;
        long bytes = await AllocationMeasurement.ObserveProcessBytesAsync(() => driver.PriorityRoundAsync());

        output.WriteLine($"{copies}, conditional {conditionalStatic}: {bytes} bytes, {work.BoardCaptures} captures, "
            + $"{work.DayNightReads} day/night, {work.SpeedReads} speed, {work.UpFaceReads} up-face, "
            + $"{work.ControlCounts} controlled counts visiting {work.ControlCountReads} permanents");
        Assert.Equal(1, resolved);
        Assert.Equal(2, passes);
        Assert.Equal(0, work.BoardCaptures);
        Assert.Equal(0, work.DayNightReads);
        Assert.Equal(0, work.SpeedReads);
        if (conditionalStatic)
        {
            Assert.InRange(work.ControlCounts, 1, 20);
            Assert.InRange(work.ControlCountReads, copies, 20 * (copies + 3));
            var power = tokens[0].GetEffectivePower();
            game.Place(game.Bob, "Forest");
            Assert.Equal(power, tokens[0].GetEffectivePower());
            game.Place(game.Alice, "Forest");
            Assert.Equal(power + 1, tokens[0].GetEffectivePower());
        }
    }
}
