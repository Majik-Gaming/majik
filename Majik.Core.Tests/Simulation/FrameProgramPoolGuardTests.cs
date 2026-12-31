using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 3 — for every frame-backed trigger, including those built by hand-written factories, a copy of the game that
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
            // The deck route builds each back face with its card, so we check both faces together.
            if (EmbeddedCardRepository.Shared.GetByName(name) is null) continue;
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

        // This linked trigger has a synthetic definition until its first printed caller is proved.
        var copier = await ChosenSubtypeSpellCopyTests.EnterCopier(game, "Bear");
        var copyTrigger = Assert.Single(Triggers(copier));
        var linked = Assert.IsType<TriggerProgram.FrameProgram>(copyTrigger.Program);
        frames.TryAdd(linked.Frame.When.GetType().Name, 1);
        await CheckProgram(game, copier, copyTrigger, linked, "linked as-enters subtype choice");

        // The self-cast line is ready ahead of the Equipment that prints it.
        var selfCast = new TriggeredAbilityDef(new TriggerDef.SelfCast(),
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep))
        {
            FunctionsIn = ZoneType.Stack,
        };
        var relic = (Card)DefinitionBuild.Build(
            CardDefinition.Artifact("Fixture Self-Cast Copy", "{0}").WithAbility(selfCast).Build(), game.Alice);
        var selfTrigger = Assert.Single(Triggers(relic));
        var selfProgram = Assert.IsType<TriggerProgram.FrameProgram>(selfTrigger.Program);
        frames.TryAdd(selfProgram.Frame.When.GetType().Name, 1);
        await CheckProgram(game, relic, selfTrigger, selfProgram, "copy the source's own committed cast");

        foreach (var (shape, count) in frames) output.WriteLine($"[FRAMES] {shape}: {count}");
        output.WriteLine($"[FRAMES] {seen} cards, {frames.Values.Sum()} frames");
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

        if (again.HasTypedMode) await CheckAnnouncedModes(game, again, because);
        else
        {
            // Selection checks the shape of a nonmodal announcement. The game cases exercise legality.
            again.SetChosenTargets(again.TargetRequests.Select(request =>
                (IReadOnlyList<object>)Enumerable.Repeat<object>(card, request.MinTargets).ToArray()).ToArray());
            TriggerProgram.Select(again, TriggerSite.StackSeated).Should().Be(TriggerCarry.Build, because);
            TriggerProgram.Select(again, TriggerSite.StackSupplied).Should().Be(TriggerCarry.Build, because);
        }
    }

    private static async Task CheckAnnouncedModes(TestGame game, TriggeredAbility ability, string because)
    {
        TriggerSite[] routes = [TriggerSite.StackSeated, TriggerSite.StackSupplied];
        TriggerProgram.Select(ability, TriggerSite.Waiting).Should().Be(TriggerCarry.Build, because);
        foreach (var route in routes)
            TriggerProgram.Select(ability, route).Should().Be(TriggerCarry.Unsupported, because);

        var agent = game.Script(game.Alice);
        // An "up to" request is still asked: with nothing queued for it, none is chosen (CR 601.2c, 115.1).
        agent.OtherTargets = _ => [];
        var agents = new Dictionary<Player, IPlayerAgent> { [game.Alice] = agent };
        var stack = game.Services.Stack;
        var modes = Enumerable.Range(0, ability.ModeRequest!.Modes.Count).ToArray();
        var targetsByMode = modes.Select(mode => ability.TargetRequests.Where(r => r.ModeIndex == mode).ToArray()).ToArray();
        var capturedTarget = ability.TargetRequests.FirstOrDefault(r => r.Filter is TriggeringPlayerPermanentSelector);
        ICard? artifact = null;
        if (capturedTarget is not null)
        {
            ability.SetTriggeringPlayer(game.Bob);
            // CR 700.2e: a mode whose required target is absent cannot be announced.
            var unavailable = capturedTarget.ModeIndex!.Value;
            agent.QueueMode(unavailable);
            var declined = await Announce();
            declined.Trigger.ModeOfEntry(declined.Entry.EntryId)!.Value.Choice.Should().NotContain(unavailable, because);
            stack.Remove(declined.Entry).Should().BeTrue(because);
            artifact = game.Place(game.Bob, "Darksteel Relic");
        }

        List<Card> fixtures = [];
        IStackObject[] stackFixtures = [];
        if (ability.TargetRequests.Count > 0 && capturedTarget is null)
        {
            using var scope = game.Game.EnterScope();
            var giant = game.Place(game.Bob, "Hill Giant");
            var creature = (Card)game.Game.CreateCard(game.Bob, "Grizzly Bears");
            var spell = game.PushSpell(game.Bob, creature);
            var activation = new ActivatedAbility(giant, game.Bob);
            stack.Push(activation);
            stackFixtures = [spell, activation];
            fixtures =
            [
                game.Place(game.Alice, "Grizzly Bears"),
                game.Place(game.Alice, "Young Wolf"),
                giant,
                game.Place(game.Alice, "Darksteel Relic"),
                game.Place(game.Bob, "Sol Ring"),
                game.Place(game.Bob, "Glorious Anthem"),
                game.Place(game.Alice, new Artifact("Fixture Artifact Token", "") { IsToken = true }),
                game.Place(game.Alice, "Sol Ring", ZoneType.Graveyard),
                game.Place(game.Alice, "Glorious Anthem", ZoneType.Graveyard),
                game.Place(game.Alice, "Black Panther, Vanguard", ZoneType.Graveyard),
                game.Place(game.Alice, "Class-F Shuttlecraft", ZoneType.Graveyard),
                game.Place(game.Alice, "Forest", ZoneType.Graveyard),
                creature,
            ];
        }

        var context = game.Context(game.Alice);
        var chooser = new TargetChooser(game.Alice, ability.Source) { ThatPlayer = ability.TriggeringPlayer };
        foreach (var mode in modes)
        {
            if (ability.ModeRequest.MinModes == 0) agent.QueueModes(mode);
            else agent.QueueMode(mode);
            var expectedSlots = new List<IReadOnlyList<object>>();
            if (ability.TargetRequests.Count > 0)
                foreach (var slotMode in modes)
                {
                    var requests = targetsByMode[slotMode];
                    if (requests.Length == 0) expectedSlots.Add([]);
                    foreach (var request in requests)
                    {
                        if (slotMode != mode)
                        {
                            expectedSlots.Add([]);
                            continue;
                        }
                        var targets = TargetEvaluator.Candidates(request.Spec, context, chooser).Take(request.MinTargets).ToArray();
                        targets.Should().HaveCount(request.MinTargets, because);
                        if (request == capturedTarget) targets.Should().Equal(artifact!);
                        if (targets.Length > 0) agent.QueueTargets(targets);
                        expectedSlots.Add(targets);
                    }
                }

            var (entry, announced) = await Announce();
            announced.ModeOfEntry(entry.EntryId)!.Value.Choice.Should().Equal(mode);
            var slots = announced.HeldTargetsForChange.Slots;
            slots.Should().HaveCount(expectedSlots.Count, because);
            for (var slot = 0; slot < expectedSlots.Count; slot++)
                slots[slot].Select(target => target.Current).Should().Equal(expectedSlots[slot], because);
            TriggerProgram.Select(announced, TriggerSite.Waiting).Should()
                .Be(slots.Count == 0 ? TriggerCarry.Build : TriggerCarry.Unsupported, because);
            foreach (var route in routes)
            {
                TriggerProgram.Select(announced, route, entry.EntryId).Should().Be(TriggerCarry.Build, because);
                TriggerProgram.Select(announced, route).Should().Be(TriggerCarry.Unsupported, because);
                TriggerProgram.Select(announced, route, Guid.Empty).Should().Be(TriggerCarry.Unsupported, because);
            }
            stack.Remove(entry).Should().BeTrue(because);
        }
        foreach (var fixture in stackFixtures) stack.Remove(fixture).Should().BeTrue(because);
        if (artifact is not null) game.Leave(artifact, ZoneType.Graveyard);
        foreach (var fixture in fixtures)
            game.Services.Zones.MoveCard(fixture, fixture.Zone, ZoneType.Exile, fixture.Owner);

        async Task<(StackEntry Entry, TriggeredAbility Trigger)> Announce()
        {
            // Each announcement exercises one mode independently of the previous turn's choices.
            game.SetTurn(game.Alice, turn: game.Game.TurnNumber + 1);
            var priorEntries = stack.Count;
            game.Services.Triggers.EnqueuePending(ability);
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, game.Context());
            var added = stack.TargetableEntries().Skip(priorEntries).Should().ContainSingle(because).Which;
            var entry = added.Should().BeOfType<StackEntry>(because).Subject;
            return (entry, entry.Object.Should().BeOfType<TriggeredAbility>(because).Subject);
        }
    }
}
