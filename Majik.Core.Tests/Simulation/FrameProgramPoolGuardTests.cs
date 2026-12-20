using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 3 — every triggered ability a definition card is built with is its frame, and a copy of the game that
/// builds the frame again over its own bearer makes the ability the card has (CR 113.7a, 603.1, 603.3a): the same
/// condition, zones, description and target requirements. A frame that stopped being the whole of its ability would
/// be carried as something it is not, so this fails the day one does.
/// </summary>
[Trait("Category", "Guard")]
public sealed class FrameProgramPoolGuardTests(ITestOutputHelper output)
{
    private static IEnumerable<TriggeredAbility> Triggers(Card card) =>
        card.AbilitiesOfEveryFace.Select(ability => ability is ConditionalSelfGrant grant ? grant.Ability : ability).OfType<TriggeredAbility>();

    private static string Describe(TriggeredAbility ability) => string.Join(" ; ", [
        ability.Condition.GetType().FullName!,
        ability.Condition.ZoneTiming.ToString(),
        string.Join(",", ability.ActiveZones.Order()),
        string.Join("/", ability.Effects.Select(effect => effect.Description)),
        string.Join("/", ability.TargetRequests.Select(request =>
            $"{request.Description}|{request.MinTargets}|{request.MaxTargets}|{request.Intent}|{request.Filter}|{request.NotItsSource}")),
        ability.OptionalPrompt is null ? "" : "optional",
        ability.InterveningIf is null ? "" : "if",
        ability.IsReflexive ? "reflexive" : "",
    ]);

    [Fact]
    public async Task EveryFrameOfADefinitionCard_IsBuiltAgainAsTheSameAbility_AndSelectedOnEveryRoute()
    {
        using var game = new TestGame();
        var frames = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var seen = 0;
        var framesOnNonpermanentCards = 0;
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is null) continue;
            var card = (Card)game.Game.CreateCard(game.Alice, name);
            seen++;
            foreach (var ability in Triggers(card))
            {
                if (ability.Program is not TriggerProgram.FrameProgram program) continue;
                if (card is not Permanent) framesOnNonpermanentCards++;
                frames[program.Frame.When.GetType().Name] = frames.GetValueOrDefault(program.Frame.When.GetType().Name) + 1;
                var because = $"{name}: {program.Frame.When.Words}";
                await CheckProgram(game, card, ability, program, because);
            }
        }

        frames.Keys.Should().NotContain(nameof(Majik.Core.Definitions.TriggerDef.Reflexive), "the resolution creates the firing");
        var (source, firing) = await ReflexiveFrameGame.PayAndCreateAsync(game);
        var reflexive = Assert.IsType<TriggerProgram.FrameProgram>(firing.Program);
        frames.Add(reflexive.Frame.When.GetType().Name, 1);
        await CheckProgram(game, source, firing, reflexive, "paid resolution-created trigger");

        foreach (var (shape, count) in frames) output.WriteLine($"[FRAMES] {shape}: {count}");
        output.WriteLine($"[FRAMES] {seen} definition cards, {frames.Values.Sum()} frames");
        framesOnNonpermanentCards.Should().BePositive("a graveyard ability on an instant uses the same waiting and stacked frame routes");
        frames.Keys.Should().BeEquivalentTo(typeof(Majik.Core.Definitions.TriggerDef).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(Majik.Core.Definitions.TriggerDef).IsAssignableFrom(type)).Select(type => type.Name),
            "each printed or resolution-created shape is exercised through its own route");
    }

    private static async Task CheckProgram(TestGame game, Card card, TriggeredAbility ability,
        TriggerProgram.FrameProgram program, string because)
    {
        TriggerProgram.Select(ability, TriggerSite.Waiting).Should().Be(TriggerCarry.Build, because);
        var stamp = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var again = program.Build(card, game.Alice, new TriggerIdentity(Guid.NewGuid(), stamp, 5));
        again.Source.Should().BeSameAs(card, because);
        again.Program.Should().Be(program, because);
        (again.Timestamp, again.ReplayTriggerSlot).Should().Be((stamp, 5), because);
        Describe(again).Should().Be(Describe(ability), because);

        // Selection checks the shape of an announcement. The game cases exercise legality.
        again.SetChosenTargets(again.TargetRequests.Select(request =>
            (IReadOnlyList<object>)Enumerable.Repeat<object>(card, request.MinTargets).ToArray()).ToArray());
        if (again.HasTypedMode) await CheckAnnouncedModes(game, again, because);
        else
        {
            TriggerProgram.Select(again, TriggerSite.StackSeated).Should().Be(TriggerCarry.Build, because);
            TriggerProgram.Select(again, TriggerSite.StackSupplied).Should().Be(TriggerCarry.Build, because);
        }
    }

    private static async Task CheckAnnouncedModes(TestGame game, TriggeredAbility ability, string because)
    {
        TriggerSite[] routes = [TriggerSite.StackSeated, TriggerSite.StackSupplied];
        foreach (var route in routes)
            TriggerProgram.Select(ability, route).Should().Be(TriggerCarry.Unsupported, because);

        var agent = game.Script(game.Alice);
        var agents = new Dictionary<Player, IPlayerAgent> { [game.Alice] = agent };
        var stack = game.Services.Stack;
        for (var mode = 0; mode < ability.ModeRequest!.Modes.Count; mode++)
        {
            agent.QueueMode(mode);
            game.Services.Triggers.EnqueuePending(ability);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, game.Context());

            var entry = stack.TargetableEntries().OfType<StackEntry>().Should().ContainSingle(because).Which;
            var announced = entry.Object.Should().BeOfType<TriggeredAbility>(because).Subject;
            announced.ModeOfEntry(entry.EntryId)!.Value.Choice.Should().Equal(mode);
            foreach (var route in routes)
            {
                TriggerProgram.Select(announced, route, entry.EntryId).Should().Be(TriggerCarry.Build, because);
                TriggerProgram.Select(announced, route).Should().Be(TriggerCarry.Unsupported, because);
                TriggerProgram.Select(announced, route, Guid.Empty).Should().Be(TriggerCarry.Unsupported, because);
            }
            stack.Remove(entry).Should().BeTrue(because);
        }
    }
}
