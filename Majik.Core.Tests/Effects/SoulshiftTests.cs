using System.Diagnostics;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Effects;

public sealed class SoulshiftTests(ITestOutputHelper output)
{
    private const string Kami = "Kami of Empty Graves";
    private const string Garami = "Forked-Branch Garami";
    private const string Spirit = "Lantern Kami";

    // CR 702.46a, 400.7, 603.10a. Look back to find the ability, then target the new graveyard object.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheGrantedInstanceCanTargetItsOwnGraveyardObject(bool grant)
    {
        using var game = Table();
        var bearer = (Permanent)game.Place(game.Alice, Kami);
        if (grant) game.Services.Effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Soulshift", 4)));
        var script = game.Script(game.Alice);
        if (grant) Answer(script, bearer, true);

        game.Leave(bearer, ZoneType.Graveyard);
        Assert.Equal(grant ? 2 : 1, game.Services.Triggers.PendingCount);
        Assert.Empty(script.TargetRequestsSeen);
        Assert.Empty(script.YesNoAsked);
        await game.ResolveAsync();

        Assert.Equal(grant ? ZoneType.Hand : ZoneType.Graveyard, bearer.Zone);
        Assert.Equal(grant ? 1 : 0, script.TargetRequestsSeen.Count);
        Assert.Equal(grant ? 1 : 0, script.YesNoAsked.Count);
    }

    [Fact]
    public async Task ADefinitionOnANoncreatureCanReturnAKindredSpiritAtTheManaValueLimit()
    {
        using var game = Table();
        var definition = CardDefinition.Artifact("Definition bearer", "{1}")
            .WithAbility(new AbilityDef.Keyword("Soulshift") { Value = 3 });
        var bearer = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var target = new Instant("Kindred Spirit", "{2}{W}", subtypes: [CardSubtype.Spirit]);
        target.AddCardType(CardType.Kindred);
        game.Place(game.Alice, target, ZoneType.Graveyard);
        game.Place(game.Alice, "Burr Grafter", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, Spirit, ZoneType.Graveyard);
        var script = game.Script(game.Alice);
        Answer(script, target, true);

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        var request = Assert.Single(script.TargetRequestsSeen);
        Assert.Same(target, Assert.Single(request.LegalCandidates));
        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task EveryFixedValueIncludesItsBoundaryAndExcludesTheNextManaValue(int value)
    {
        using var game = Table();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Soulshift", value)));
        var target = MakeSpirit("At the cap", value == 0 ? "{X}" : $"{{{value}}}", ZoneType.Graveyard);
        MakeSpirit("Above the cap", $"{{{value + 1}}}", ZoneType.Graveyard);
        MakeSpirit("On the battlefield", "{0}", ZoneType.Battlefield);
        Answer(game.Script(game.Alice), target, true);

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Same(target, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Hand, target.Zone);

        Card MakeSpirit(string name, string cost, ZoneType zone) =>
            game.Place(game.Alice, new Creature(name, cost, 1, 1, subtypes: [CardSubtype.Spirit]), zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatLeavesAndReturnsIsIllegalWhileTheAbilityOutlivesItsSource(bool moveTarget)
    {
        using var game = Table();
        var bearer = game.Place(game.Alice, Kami);
        var target = game.Place(game.Alice, Spirit, ZoneType.Graveyard);
        var other = game.Place(game.Alice, "Elder Pine of Jukai", ZoneType.Graveyard);
        var script = game.Script(game.Alice);
        Answer(script, target, true);
        game.Leave(bearer, ZoneType.Graveyard);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Same(target, Held(Assert.Single(Firings(game.Services))));
            game.Services.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Exile);
            if (moveTarget)
            {
                game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Graveyard);
            }
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        Assert.Equal(moveTarget ? ZoneType.Graveyard : ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        Assert.Equal(moveTarget ? 0 : 1, script.YesNoAsked.Count);
        Assert.Single(script.TargetRequestsSeen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExileDoesNotTriggerRegardlessOfWhetherItReplacedDeath(bool replaced)
    {
        using var game = Table();
        var bearer = game.Place(game.Alice, Kami);
        game.Place(game.Alice, Spirit, ZoneType.Graveyard);
        if (replaced) game.Place(game.Carol, "Rest in Peace");

        game.Leave(bearer, replaced ? ZoneType.Graveyard : ZoneType.Exile);
        Assert.Equal(ZoneType.Exile, bearer.Zone);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public async Task MovingToTheGraveyardFromOutsideTheBattlefieldDoesNotTrigger(ZoneType from)
    {
        using var game = Table();
        var bearer = game.Place(game.Alice, Kami, from);
        game.Place(game.Alice, Spirit, ZoneType.Graveyard);

        await game.Services.Zones.MoveCardAsync(bearer, from, ZoneType.Graveyard, Context(game));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }

    // CR 702.46b, 603.3d, 608.2b. Both instances choose before either resolves.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task SimultaneousDeathsSupplyBothTargetsAndEachFiringRechecksItsOwn(bool reverse, bool counterFirst)
    {
        using var game = Table();
        var bearer = game.Place(game.Alice, Garami);
        var target = game.Place(game.Alice, Spirit);
        var other = game.Place(game.Alice, "Waxmane Baku");
        var token = Assert.Single(TokenFactory.CreateCopies((Permanent)target, game.Alice));
        var counter = game.Place(game.Alice, "Tale's End", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueTargets([target]);
        script.QueueTargets([target]);
        script.QueueYesNo(true);
        ZoneMove[] moves = [new(bearer, ZoneType.Graveyard), new(target, ZoneType.Graveyard),
            new(other, ZoneType.Graveyard), new(token, ZoneType.Graveyard)];
        await game.Services.Zones.MoveCardsToAsync(reverse ? moves.Reverse().ToArray() : moves, Context(game));
        if (counterFirst) script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            script.QueueTargets([Firings(game.Services)[0]]);
            game.AddMana(game.Alice, "CU");
            return new PriorityAction.CastSpell(counter, []);
        });

        await game.ResolveAsync();

        Assert.Equal(2, script.TargetRequestsSeen.Count(r => r.LegalCandidates.Contains(other)));
        Assert.All(script.TargetRequestsSeen.Where(r => r.LegalCandidates.Contains(other)), r =>
            Assert.True(r.LegalCandidates.ToHashSet().SetEquals([target, other])));
        Assert.Equal(counterFirst ? ZoneType.Graveyard : ZoneType.Hand, counter.Zone);
        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        Assert.Single(script.YesNoAsked);
    }

    [Fact]
    public async Task ReturningTheChosenCardHonorsItsOwnersReplacementChoice()
    {
        using var game = Table();
        var bearer = game.Place(game.Bob, Kami);
        var target = game.Place(game.Bob, Spirit, ZoneType.Graveyard);
        var script = game.Script(game.Bob);
        Answer(script, target, true);
        script.QueueReplacementOrder(1);
        foreach (var destination in new[] { ZoneType.Exile, ZoneType.Library })
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.Card == target && intent.FromZone == ZoneType.Graveyard && intent.ToZone == ZoneType.Hand,
                (intent, _) => intent with { ToZone = destination }));

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Single(script.YesNoAsked);
        Assert.Equal(2, Assert.Single(script.ReplacementOrdersAsked).Count);
        Assert.Equal(ZoneType.Library, target.Zone);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task ACopyEffectAndItsTokenCopyBringBothInstancesThroughASimultaneousDeath()
    {
        using var game = Table();
        var original = (Permanent)game.Place(game.Alice, Garami);
        var copy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        var token = TokenFactory.CreateOnBattlefield(TokenFactory.CopiableValuesOf(copy), game.Carol, game.Services.Zones);
        var expected = new[] { game.Alice, game.Bob, game.Carol };
        foreach (var player in expected)
        {
            var first = game.Place(player, Spirit, ZoneType.Graveyard);
            var second = game.Place(player, "Burr Grafter", ZoneType.Graveyard);
            Answer(game.Script(player), first, true);
            Answer(game.Script(player), second, false);
        }

        await game.Services.Zones.MoveCardsToAsync([new(original, ZoneType.Graveyard), new(copy, ZoneType.Graveyard),
            new(token, ZoneType.Graveyard)], Context(game));
        Assert.Equal(6, game.Services.Triggers.PendingCount);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var firings = Firings(game.Services);
            Assert.Equal(expected.SelectMany(p => new[] { p, p }), firings.Select(f => f.Controller));
            Assert.All(firings, f => Assert.Equal(4, f.KeywordValue));
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        foreach (var player in expected)
        {
            Assert.Equal("Burr Grafter", Assert.Single(player.Zones.Hand.CardsView).Name);
            Assert.Equal(2, game.Script(player).YesNoAsked.Count);
        }
        Assert.DoesNotContain(token, game.Carol.Zones.Graveyard.CardsView);
    }

    public static TheoryData<string, bool, bool> Forks => new()
    {
        { "stolen", true, false }, { "stolen", true, true }, { "stolen", false, false }, { "stolen", false, true },
        { "token", true, false }, { "token", true, true }, { "token", false, false }, { "token", false, true },
        { "grant", true, false }, { "grant", true, true }, { "grant", false, false }, { "grant", false, true },
    };

    [Theory]
    [MemberData(nameof(Forks))]
    public async Task ForksKeepTheFiringAndResolveTheirOwnChoices(string route, bool waiting, bool withStack)
    {
        using var game = Table();
        var bearer = route == "token"
            ? Assert.Single(TokenFactory.CreateCopies((Permanent)game.Place(game.Alice, Garami), game.Bob))
            : (Permanent)game.Place(route == "grant" ? game.Bob : game.Alice, route == "grant" ? "Grizzly Bears" : Kami);
        var instances = route == "token" ? 2 : 1;
        if (route == "stolen") game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Bob));
        if (route == "grant") game.Services.Effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Soulshift", 3)));
        var liveTarget = game.Place(game.Bob, Spirit, ZoneType.Graveyard);
        var branchTarget = game.Place(game.Bob, "Elder Pine of Jukai", ZoneType.Graveyard);
        var a = game.Place(game.Alice, Spirit, ZoneType.Graveyard);
        var c = game.Place(game.Carol, Spirit, ZoneType.Graveyard);
        for (var i = 0; i < instances; i++) Answer(game.Script(game.Bob), liveTarget, false);
        game.Leave(bearer, ZoneType.Graveyard);

        Task? branch = null;
        if (waiting) await CheckBranches();
        else game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            branch = Task.Run(CheckBranches);
            // Keep priority paused while the fork reads the live position.
            try { branch.GetAwaiter().GetResult(); }
            catch { /* Await below so the test sees any failure. */ }
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        if (!waiting) await Assert.IsAssignableFrom<Task>(branch);

        Assert.Equal(ZoneType.Graveyard, liveTarget.Zone);
        Assert.Equal(ZoneType.Graveyard, branchTarget.Zone);
        Assert.Equal(ZoneType.Graveyard, a.Zone);
        Assert.Equal(ZoneType.Graveyard, c.Zone);
        Assert.Equal(instances, game.Script(game.Bob).TargetRequestsSeen.Count);
        Assert.Equal(instances, game.Script(game.Bob).YesNoAsked.Count);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Empty(game.Script(game.Carol).TargetRequestsSeen);

        async Task CheckBranches()
        {
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            using var copy = new GameCopy(game, withStack: withStack);
            var parentFirst = copy.Of(liveTarget);
            var parentSecond = copy.Of(branchTarget);
            using (var nested = copy.Fork())
                await ResolveBranch(nested, copy.Of(game.Bob), parentFirst, parentSecond);
            Assert.Equal(ZoneType.Graveyard, parentFirst.Zone);
            Assert.Equal(ZoneType.Graveyard, parentSecond.Zone);
            await ResolveBranch(copy, game.Bob, liveTarget, branchTarget);
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }

        async Task ResolveBranch(GameCopy copy, Player sourceController, Card first, Card second)
        {
            Assert.Empty(copy.Sandbox.State.StackCopyIssues);
            Assert.Equal(waiting ? instances : 0, copy.Services.Triggers.PendingCount);
            var branchFirst = copy.Of(first);
            var branchSecond = copy.Of(second);
            var script = copy.Script(sourceController);
            if (waiting)
            {
                for (var i = 0; i < instances; i++) script.QueueTargets([branchSecond]);
            }
            else
            {
                var firings = Firings(copy.Services);
                Assert.Equal(instances, firings.Length);
                Assert.All(firings, firing => Assert.Same(branchFirst, Held(firing)));
            }
            script.QueueYesNo(true);
            await copy.ResolveAsync();
            Assert.Equal(waiting ? ZoneType.Graveyard : ZoneType.Hand, branchFirst.Zone);
            Assert.Equal(waiting ? ZoneType.Hand : ZoneType.Graveyard, branchSecond.Zone);
            Assert.Single(script.YesNoAsked);
            Assert.Empty(Firings(copy.Services));
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ConcessionRemovesOnlyTheDepartingControllersFiring(bool waiting, bool controllerLeaves)
    {
        using var game = Table();
        var bearer = game.Place(game.Bob, Kami);
        var target = game.Place(game.Bob, Spirit, ZoneType.Graveyard);
        var leaver = controllerLeaves ? game.Bob : game.Carol;
        var script = game.Script(game.Bob);
        Answer(script, target, true);
        game.Leave(bearer, ZoneType.Graveyard);
        Task? concession = null;
        if (waiting) concession = game.Game.ConcedeWhenNextChecked(leaver);
        else game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Single(Firings(game.Services));
            concession = game.Game.ConcedeWhenNextChecked(leaver);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        Assert.True(leaver.HasLost);
        Assert.Equal(controllerLeaves && waiting ? 0 : 1, script.TargetRequestsSeen.Count);
        Assert.Equal(controllerLeaves ? 0 : 1, script.YesNoAsked.Count);
        if (!controllerLeaves) Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 10, 1, 2)]
    [InlineData(10, 100, 100, 1)]
    [InlineData(100, 1, 1, 2)]
    [InlineData(100, 100, 0, 1)]
    [InlineData(100, 100, 100, 2)]
    public async Task SimultaneousDeathsAndGraveyardsScale(int deaths, int graveyard, int eligible, int instances)
    {
        using var game = Table();
        var targets = Enumerable.Range(0, graveyard).Select(i =>
            game.Place(game.Bob, i < eligible ? Spirit : "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        var moves = Enumerable.Range(0, deaths).Select(_ =>
            new ZoneMove(game.Place(game.Bob, instances == 1 ? Kami : Garami), ZoneType.Graveyard)).ToArray();
        var script = game.Script(game.Bob);
        for (var i = 0; eligible > 0 && i < deaths * instances; i++) Answer(script, targets[i % eligible], false);

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        await game.Services.Zones.MoveCardsToAsync(moves, Context(game));
        Assert.Equal(deaths * instances, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        output.WriteLine($"{deaths} deaths, {graveyard} graveyard cards, {instances} instances: "
            + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms process CPU, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - bytes:N0} allocated bytes");

        Assert.Equal(eligible == 0 ? 0 : deaths * instances, script.TargetRequestsSeen.Count);
        Assert.Equal(script.TargetRequestsSeen.Count, script.YesNoAsked.Count);
        Assert.All(script.TargetRequestsSeen, request => Assert.Equal(eligible, request.LegalCandidates.Count));
        Assert.All(targets, target => Assert.Equal(ZoneType.Graveyard, target.Zone));
    }

    private static TestGame Table() => new(carol: new());

    private static ResolutionContext Context(TestGame game) => ResolutionContext.For(game.Alice, null, game.Context(), null);

    private static TriggeredAbility[] Firings(GameServices services) => services.Stack.GetAll()
        .OfType<TriggeredAbility>().Where(t => t.KeywordName == "Soulshift").ToArray();

    private static Card Held(TriggeredAbility firing) => Assert.IsAssignableFrom<Card>(Assert.Single(Assert.Single(firing.ChosenTargets)));

    private static void Answer(ScriptedAgent script, Card target, bool yes)
    {
        script.QueueTargets([target]);
        script.QueueYesNo(yes);
    }
}
