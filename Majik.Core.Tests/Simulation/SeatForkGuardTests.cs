using System.Reflection;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class SeatForkGuardTests
{
    [Fact]
    public void ASeatForkAndItsChildCannotReachDeferredLibraryCardsBeforeAnyReads()
    {
        using var live = new TestGame(alice: new(Deck: ["Stinkweed Imp", "Forest"]),
            bob: new(Deck: ["Urborg, Tomb of Yawgmoth", "Orcish Bowmasters"]));
        var originals = live.Players.SelectMany(p => p.Zones.Library.CardsView).Cast<Card>().ToArray();

        // The trusted donor's library cards still hold their deferred behavior.
        var trusted = GameBuilder.BuildCopy(live.Players).Game;
        var deferred = typeof(Card).GetField("_pendingBehaviour", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var library = trusted.Players.SelectMany(p => p.Zones.Library.CardsView).Cast<Card>().ToArray();
        var builds = library.Select(card => deferred.GetValue(card)).ToArray();
        Assert.All(builds, value => Assert.NotNull(value));

        var (first, state) = Fork(trusted, "Island");
        var (second, childState) = Fork(first, "Mountain");
        foreach (var fork in new[] { GameGraph.Of(first, state), GameGraph.Of(second, childState) })
        {
            foreach (var card in originals.Concat(library))
            {
                Assert.False(fork.Reaches(card));
                if (card.PrintedBuild is { } print) Assert.False(fork.Reaches(print));
            }
        }
        Assert.Equal(builds, library.Select(card => deferred.GetValue(card)).ToArray());
    }

    [Theory]
    [InlineData(false, false, "Forest")]
    [InlineData(false, true, "Orcish Bowmasters")]
    [InlineData(true, false, "Orcish Bowmasters")]
    [InlineData(true, true, "Forest")]
    public void ThePublicMeleeFiringKeepsTheSourceAllSawWhenItIsHiddenInAHand(bool stacked, bool supplied, string hidden)
    {
        using var live = new TestGame(alice: new(Deck: [hidden]));
        var wings = (Creature)live.Place(live.Bob, "Wings of the Guard");
        live.Game.BeginCombat(live.Bob).DeclareAttackers([new(wings, live.Alice)]);
        live.Services.EventBus.Publish(new CreatureAttacksEvent(wings, live.Alice));
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
        live.Leave(wings, ZoneType.Hand);

        var parent = Fork(live.Game, wings, "Elvish Mystic");
        var child = Fork(parent.Game, parent.Game.Players[1].Zones.Hand.CardsView.Single(), "Grizzly Bears");
        foreach (var copy in new[] { parent, child })
        {
            var services = copy.Game.Services;
            var firing = stacked ? services.Stack.ObjectsTopFirst.OfType<TriggeredAbility>().Single()
                : services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single();
            // CR 400.7, 608.2h: the source is the permanent that attacked. Which card of the hand it is now is hidden.
            var assigned = copy.Game.Players[1].Zones.Hand.CardsView.Single();
            var gone = Assert.IsAssignableFrom<Creature>(firing.Source);
            Assert.Equal("Wings of the Guard", gone.Name);
            Assert.Equal(ZoneType.None, gone.Zone);
            Assert.NotSame(assigned, gone);
            Assert.NotEqual(assigned.InstanceId, gone.InstanceId);
            Assert.Same(copy.Game.Players[0], firing.TriggeringAttack!.Attacked);
            Assert.False(services.Triggers.IsRegistered(firing.RegisteredOriginal));
            Assert.Equal(supplied, copy.State.Stack is not null);
            Assert.False(GameGraph.Of(copy.Game, copy.State).Paths.ContainsKey(wings));
        }

        (Majik.Core.Game.Game Game, ClonedGame State) Fork(Majik.Core.Game.Game source, ICard inHand, string print)
        {
            var library = source.Players[0].Zones.Library.CardsView.Single();
            var plan = new SeatForkPlan(source.Players[0], new Dictionary<ICard, string>
            {
                [inHand] = print,
                [library] = "Island",
            });
            Assert.True(GameBuilder.TryBuildSeatCopy(source.Players, plan, out var fork, out var refusal,
                liveStack: supplied ? source.Services.Stack : null), refusal.ToString());
            return fork!.Value;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ADefinitionFiringKeepsItsConcealedTarget(bool supplied, bool changedRepresentation)
    {
        using var live = new TestGame(bob: new(Deck: ["Grizzly Bears"]));
        var manifest = ManifestEffect.Resolve(live.Bob, live.Services.Zones)!;
        var physical = Assert.IsAssignableFrom<Permanent>(manifest.UnderlyingCard);
        live.Script(live.Alice).QueueTargets([manifest]);
        live.Enter(live.Alice, "Bond Beetle");
        await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
            live.Players.ToDictionary(player => player, player => (IPlayerAgent)live.Script(player)), live.Context());
        var liveFiring = Assert.IsType<TriggeredAbility>(live.Services.Stack.Top);
        Assert.IsType<TriggerProgram.FrameProgram>(liveFiring.Program);
        var stamp = Assert.Single(Assert.Single(liveFiring.HeldTargetsForChange.Slots)).Object;

        Permanent hidden = manifest;
        if (changedRepresentation)
        {
            // CR 708.8: the held target still names this permanent after the stand-in is gone.
            Assert.Same(physical, manifest.TryTurnFaceUp());
            physical.MarkFaceDown();
            hidden = physical;
        }
        Assert.False(SeatCardView.Of(live.Alice, hidden).MayKnowFace);

        var parent = Fork(live.Game, hidden, "Island", out var names);
        var parentTarget = Assert.IsType<ManifestedCreature>(names.CopyOf(hidden));
        var child = Fork(parent.Game, parentTarget, "Mountain", out var childNames);
        var childTarget = Assert.IsType<ManifestedCreature>(childNames.CopyOf(parentTarget));
        Assert.Equal(liveFiring.Id, names.LiveIdOf(parent.Game.Services.Stack.Top!.Id));
        foreach (var (copy, target, print) in new[] { (parent, parentTarget, "Island"), (child, childTarget, "Mountain") })
        {
            Assert.True(copy.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top);
            var held = Assert.Single(Assert.Single(firing.HeldTargetsForChange.Slots));
            Assert.NotEqual(liveFiring.Id, firing.Id);
            Assert.NotEqual(stamp, held.Object);
            Assert.Equal(target.Ref, held.Object);
            Assert.Same(target, held.Chosen);
            Assert.Same(target, held.Current);
            Assert.Equal(print, target.UnderlyingCard.Name);
            var graph = GameGraph.Of(copy.Game, copy.State);
            Assert.False(graph.Reaches(manifest));
            Assert.False(graph.Reaches(physical));
            if (physical.PrintedBuild is { } build) Assert.False(graph.Reaches(build));

            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, copy.Game.Services.Stack.Count);
        }
        Assert.Equal(0, hidden.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Same(liveFiring, live.Services.Stack.Top);

        SandboxGame Fork(Majik.Core.Game.Game source, ICard target, string print, out SeatForkHandles handles)
        {
            var plan = new SeatForkPlan(source.Players[0], new Dictionary<ICard, string> { [target] = print });
            Assert.True(SandboxGame.TryFromSeat(source.Players, plan, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                out var copy, out var made, out var refusal, liveStack: supplied ? source.Services.Stack : null), refusal.ToString());
            handles = made!;
            return copy!;
        }
    }

    [Fact]
    public void EachObjectStateFieldHasASeatForkDisposition()
    {
        Check(typeof(ObjectState),
            ["Permanent", "Reveals", "Permissions", "Exile", "AttackedOnTurn", "InSightSince"],
            ["Cast", "Spell", "Choices", "TurnUses"]);
        Check(typeof(PermanentState),
            ["ReturnsOnDeparture", "Counters", "IsTapped", "UntapCount", "ControlChangeCount",
                "IsFaceDown", "_goads", "FaceDownId", "Host", "EnchantOnly", "PlayerHost",
                "AttachmentList", "MarkedDamage", "DealtDeathtouchDamage", "WasDealtDamageThisTurn",
                "HasSummoningSickness", "RegenerationShields", "ExertedThisTurn",
                "CanAttackAsThoughItDidntHaveDefenderThisTurn", "IsMonstrous"],
            ["IsFlipped", "_unlockedDoorBits", "BattleProtectorId", "IsSolved", "_asItEnded",
                "LoyaltyAbilityActivatedThisTurn", "LoyaltyBody", "EvokeWasPaid", "BlitzWasPaid", "Power", "Toughness"]);

        static void Check(Type state, string[] carried, string[] omitted)
        {
            var actual = state.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(field => field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name);
            Assert.Equal(carried.Concat(omitted).Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
        }
    }

    private static (Majik.Core.Game.Game Game, ClonedGame State) Fork(Majik.Core.Game.Game game, string print)
    {
        var plan = new SeatForkPlan(game.Players[0],
            game.Players.SelectMany(p => p.Zones.Library.CardsView).ToDictionary(card => card, _ => print));
        Assert.True(GameBuilder.TryBuildSeatCopy(game.Players, plan, out var fork, out var refusal), refusal.ToString());
        return fork!.Value;
    }
}
