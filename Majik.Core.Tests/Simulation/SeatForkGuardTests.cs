using System.Reflection;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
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
                Assert.False(fork.Paths.ContainsKey(card));
                if (card.PrintedBuild is { } print) Assert.False(fork.Paths.ContainsKey(print));
            }
        }
        Assert.Equal(builds, library.Select(card => deferred.GetValue(card)).ToArray());
    }

    [Theory]
    [InlineData(false, false, "Forest")]
    [InlineData(false, true, "Orcish Bowmasters")]
    [InlineData(true, false, "Orcish Bowmasters")]
    [InlineData(true, true, "Forest")]
    public void ThePublicMeleeFiringSurvivesWhenItsSourceIsAssignedInHand(bool stacked, bool supplied, string hidden)
    {
        using var live = new TestGame(alice: new(Deck: [hidden]));
        var wings = (Creature)live.Place(live.Bob, "Wings of the Guard");
        live.Game.BeginCombat(live.Bob).DeclareAttackers([new(wings, live.Alice)]);
        live.Services.EventBus.Publish(new CreatureAttacksEvent(wings, live.Alice));
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
        live.Leave(wings, ZoneType.Hand);

        var parent = Fork(live.Game, wings, "Elvish Mystic");
        var child = Fork(parent.Game, parent.State.CardMap[wings.InstanceId], "Grizzly Bears");
        foreach (var copy in new[] { parent, child })
        {
            var services = copy.Game.Services;
            var firing = stacked ? services.Stack.ObjectsTopFirst.OfType<TriggeredAbility>().Single()
                : services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single();
            var assigned = copy.State.CardMap[wings.InstanceId];
            Assert.Same(assigned, firing.Source);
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

    [Fact]
    public void EachObjectStateFieldHasASeatForkDisposition()
    {
        Check(typeof(ObjectState),
            ["Permanent", "Reveals", "Permissions", "Exile", "AttackedOnTurn"],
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
