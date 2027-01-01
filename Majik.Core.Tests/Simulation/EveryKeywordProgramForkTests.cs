using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>#6048 — each keyword's program is built in a copy, waiting and stacked (CR 603.3), by both
/// stack selections and again in a copy of the copy, and does there what it does in the game.</summary>
public sealed class EveryKeywordProgramForkTests
{
    [Theory] // The declared attack is one firing on the stack; the same event again is one still waiting.
    [InlineData("Battle cry", false)]
    [InlineData("Battle cry", true)]
    [InlineData("Exalted", false)]
    [InlineData("Exalted", true)]
    public async Task AnAttackKeywordResolvesFromTheStackAndTheQueue(string keyword, bool supplied)
    {
        using var live = Table();
        var bearer = Body(live, live.Alice, "Bearer", keyword);
        var other = Body(live, live.Alice, "Other attacker");
        var alone = keyword == "Exalted";
        live.Script(live.Alice).QueueAttackers(new CombatPlan((alone ? [bearer] : new[] { bearer, other })
            .Select(a => new AttackerDeclaration(a, live.Bob)).ToArray()));
        var observed = false;
        live.Script(live.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            observed = true;
            live.Services.EventBus.Publish(new CreatureAttacksEvent(bearer, live.Bob));
            (live.Services.Stack.Count, live.Services.Triggers.PendingCount).Should().Be((1, 1));
            var before = Position(live);
            using var copy = new GameCopy(live, step: StepStateType.DeclareAttackers, withStack: supplied);
            Task.Run(async () =>
            {
                using (var child = copy.Fork()) await Check(child);
                await Check(copy);
            }).GetAwaiter().GetResult();
            Position(live).Should().Be(before);
            (bearer.GetEffectivePower(), other.GetEffectivePower()).Should().Be((1, 1));
            return PriorityAction.Pass;
        });

        await live.RunTurnAsync(live.Alice);

        observed.Should().BeTrue();

        async Task Check(GameCopy copy)
        {
            copy.Sandbox.State.IsComplete.Should().BeTrue();
            (copy.Services.Stack.Count, copy.Services.Triggers.PendingCount).Should().Be((1, 1));
            await copy.ResolveAsync();
            // CR 702.91a, 702.83a: each firing pumps once.
            (copy.Of(bearer).GetEffectivePower(), copy.Of(other).GetEffectivePower())
                .Should().Be(alone ? (3, 1) : (1, 3));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task IngestExilesFromTheDamagedPlayersLibraryInTheCopy(bool stacked, bool supplied)
    {
        using var live = Table();
        var bearer = Body(live, live.Alice, "Bearer", "Ingest");
        live.Services.EventBus.Publish(new CombatDamageDealtEvent(bearer, live.Carol, 1));
        // CR 113.7a: the ability exists independently of its source.
        live.Leave(bearer, ZoneType.Hand);

        await Both(live, stacked, supplied, copy =>
        {
            copy.Game.Players.Select(p => p.Zones.Exile.GetCards().Count()).Should().Equal(0, 0, 1); // CR 702.115a
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("Batterskull", false, false)]
    [InlineData("Batterskull", true, true)]
    [InlineData("Glimmer Lens", false, false)]
    [InlineData("Glimmer Lens", false, true)]
    [InlineData("Glimmer Lens", true, false)]
    [InlineData("Glimmer Lens", true, true)]
    [InlineData("White Mage's Staff", false, false)]
    [InlineData("White Mage's Staff", false, true)]
    [InlineData("White Mage's Staff", true, false)]
    [InlineData("White Mage's Staff", true, true)]
    public async Task AnEquipmentMakesItsTokenAndIsAttachedInTheCopy(string name, bool stacked, bool supplied)
    {
        using var live = Table();
        var equipment = (Permanent)await live.EnterAsync(live.Alice, name);

        await Both(live, stacked, supplied, copy =>
        {
            // CR 702.92a, 702.163a, 702.182a.
            var token = copy.Game.Players[0].Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Which;
            token.IsToken.Should().BeTrue();
            copy.Of(equipment).AttachedTo.Should().BeSameAs(token);
            return Task.CompletedTask;
        });
        equipment.AttachedTo.Should().BeNull();
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task AnEvokedCreatureIsSacrificedInTheCopyUnlessItIsANewObject(bool stacked, bool supplied, bool blinked)
    {
        using var live = Table();
        var elemental = Body(live, live.Alice, "Evoked");
        elemental.AddAbility(Majik.Core.Keywords.EvokeFactory.Build(elemental));
        elemental.PricePaid = Majik.Core.Cards.AlternativePriceKeyword.Evoke;
        live.Services.EventBus.Publish(new CardMovedEvent(elemental, ZoneType.Stack, ZoneType.Battlefield));
        live.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.KeywordName.Should().Be("Evoke");
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);

        using var copy = new GameCopy(live, withStack: supplied);
        using (var child = copy.Fork()) await Check(child, copy.Of(elemental));
        await Check(copy, elemental);
        elemental.Zone.Should().Be(ZoneType.Battlefield);

        async Task Check(GameCopy branch, Permanent original)
        {
            var mine = branch.Of(original);
            if (blinked)
            {
                await branch.MoveAsync(mine, ZoneType.Exile);
                await branch.MoveAsync(mine, ZoneType.Battlefield);
            }
            await branch.ResolveAsync();
            // CR 702.74a, 400.7: "sacrifice it" is the permanent that entered.
            mine.Zone.Should().Be(blinked ? ZoneType.Battlefield : ZoneType.Graveyard);
        }
    }

    [Theory] // CR 800.4a: the firings of a player who leaves go with them, and no others.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task APlayerWhoConcedesInTheCopyTakesOnlyTheirOwnFirings(bool stacked, bool supplied)
    {
        using var live = Table();
        var mine = (Permanent)live.Place(live.Alice, "Young Wolf");
        var theirs = (Permanent)live.Place(live.Bob, "Young Wolf");
        live.Leave(mine, ZoneType.Graveyard);
        live.Leave(theirs, ZoneType.Graveyard);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var before = Position(live);

        using var copy = new GameCopy(live, withStack: supplied);
        // Done at the next check of state-based actions, so it is awaited after the round (CR 104.3a).
        var departure = copy.Game.ConcedeWhenNextChecked(copy.Of(live.Bob));
        await copy.ResolveAsync();
        departure.IsCompleted.Should().BeTrue();

        copy.Of(mine).Zone.Should().Be(ZoneType.Battlefield);
        copy.Game.Players[0].Zones.Battlefield.GetCards().Should().ContainSingle();
        copy.Services.Stack.Count.Should().Be(0);
        Position(live).Should().Be(before);
        await live.ResolveAsync();
        theirs.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory] // CR 608.2b: a ward firing whose spell has left counters nothing, and is no missing operand.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AWardFiringWhoseSpellHasLeftIsCarriedAndDoesNothing(bool stacked, bool supplied)
    {
        using var live = Table();
        var terror = live.Place(live.Carol, "Tolarian Terror");
        var shock = live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, terror)).Should().BeTrue();
        using (live.Game.EnterScope())
            Majik.Core.CardData.OracleSpellBinder.CounterSpell(live.Services.Stack, live.Services.Stack.Top!).Should().BeTrue();

        await Both(live, stacked, supplied, copy =>
        {
            copy.Of(shock).Zone.Should().Be(ZoneType.Graveyard);
            copy.Of(terror).Zone.Should().Be(ZoneType.Battlefield);
            return Task.CompletedTask;
        });
    }

    private static async Task Both(TestGame live, bool stacked, bool supplied, Func<GameCopy, Task> check)
    {
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        (live.Services.Stack.Count, live.Services.Triggers.PendingCount).Should().Be(stacked ? (1, 0) : (0, 1));
        var before = Position(live);
        using var copy = new GameCopy(live, withStack: supplied);
        using (var child = copy.Fork()) await Resolve(child);
        await Resolve(copy);
        Position(live).Should().Be(before);

        async Task Resolve(GameCopy branch)
        {
            branch.Sandbox.State.IsComplete.Should().BeTrue();
            (branch.Services.Stack.Count, branch.Services.Triggers.PendingCount).Should().Be(stacked ? (1, 0) : (0, 1));
            await branch.ResolveAsync();
            await check(branch);
        }
    }

    private static string Position(TestGame live) => StateFingerprint.Of(live.Players, live.Services.Stack,
        live.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static TestGame Table()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        return new TestGame(seat, seat, seat);
    }

    private static Creature Body(TestGame game, Player player, string name, params string[] keywords)
    {
        var definition = CardDefinition.Creature(name, "", 1, 9);
        foreach (var keyword in keywords) definition.WithAbility(new AbilityDef.Keyword(keyword));
        return game.Place(player, (Creature)DefinitionBuild.Build(definition, player));
    }
}
