using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 608.2n — a spell or ability stays on the stack while it resolves, so what is put on the stack
/// during that resolution (CR 608.2g) can target it; it can't target itself (CR 115.5), and it finds the
/// target gone when it resolves (CR 608.2b).</summary>
[Trait("Category", "Guard")]
public sealed class ResolvingSpellIsTargetableInAGameTests
{
    private const string Rishkar = "Rishkar's Expertise";
    private const string Sram = "Sram's Expertise";

    private static string CostOf(string expertise) => expertise == Rishkar ? "4GG" : "2WW";

    private static TestGame Table(int seats) => new(
        carol: seats > 2 ? new TestSeat() : null, dave: seats > 3 ? new TestSeat() : null);

    [Theory]
    [InlineData(2, "Counterspell", Rishkar)]
    [InlineData(2, "Counterspell", Sram)]
    [InlineData(2, "Reverberate", Rishkar)]
    [InlineData(2, "Reverberate", Sram)]
    [InlineData(4, "Counterspell", Rishkar)]
    [InlineData(4, "Counterspell", Sram)]
    [InlineData(4, "Reverberate", Rishkar)]
    [InlineData(4, "Reverberate", Sram)]
    public async Task TheFreeSpellMayTargetTheOneStillResolving_AndThenFindsItGone(int seats, string name, string expertiseName)
    {
        using var game = Table(seats);
        var free = game.Place(game.Alice, name, ZoneType.Hand);
        var cast = await ScenarioKit.Cast(game, game.Alice, expertiseName, CostOf(expertiseName));
        var expertise = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
        var casts = game.Record<SpellCastEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        var shown = false;
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            candidates.Should().Contain(free);
            game.Services.Stack.GetAll().Should().BeEmpty();
            game.Services.Stack.OnStack().Should().Equal(expertise);
            game.Services.Stack.Contains(expertise).Should().BeTrue();
            var view = StateSnapshotter.Snapshot(Guid.NewGuid(), 1, StepStateType.PreCombatMain, game.Alice,
                game.Players, game.Services.Stack, game.Alice);
            view.Stack.Should().ContainSingle().Which.Id.Should().Be(expertise.Id);
            shown = true;
            return free;
        });
        game.Script(game.Alice).QueueTargets([expertise]);

        await game.ResolveAsync();

        shown.Should().BeTrue();
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        casts.Select(e => e.Spell.Card.Name).Should().Equal(name);
        cast.Zone.Should().Be(ZoneType.Graveyard);
        free.Zone.Should().Be(ZoneType.Graveyard);
        copies.Should().BeEmpty();
        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal);
        countered[0].CounteredSpell.Card.Should().BeSameAs(free);
        game.Services.Stack.OnStack().Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellCascadedIntoMayTargetTheCascadeAbilityStillResolving(int seats)
    {
        using var game = Table(seats);
        var talesEnd = game.Place(game.Alice, "Tale's End", ZoneType.Library);
        var targets = new List<object>();
        var countered = game.Record<SpellCounteredEvent>();
        var casts = game.Record<SpellCastEvent>();
        var elf = await ScenarioKit.Cast(game, game.Alice, "Bloodbraid Elf", "2RG");
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (added.StackObject is not ISpell)
                targets.Add(game.Services.Stack.TargetableEntries().Single(o => o is StackEntry e && e.EntryId == added.EntryId));
        });
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueTargets(targets);

        await game.ResolveAsync();

        targets.Should().ContainSingle();
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        casts.Select(e => e.Spell.Card.Name).Should().Equal("Bloodbraid Elf", "Tale's End");
        countered.Should().ContainSingle().Which.CounteredSpell.Card.Should().BeSameAs(talesEnd);
        talesEnd.Zone.Should().Be(ZoneType.Graveyard);
        elf.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, "Counterspell", Rishkar)]
    [InlineData(4, "Reverberate", Sram)]
    public async Task ABotLeavesAloneASpellThatCouldOnlyAimAtTheOneResolving(int seats, string wasted, string expertiseName)
    {
        using var game = Table(seats);
        var counter = game.Place(game.Alice, wasted, ZoneType.Hand);
        var bolt = game.Place(game.Alice, "Shock", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, expertiseName, CostOf(expertiseName));
        var casts = game.Record<SpellCastEvent>();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));

        await game.ResolveAsync();

        // The other card of the offer is the one it casts.
        casts.Select(e => e.Spell.Card).Should().Equal(bolt);
        counter.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 707.10c, 115.5: the copy is another object than the spell that makes it, so it may target that one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyMayBeTurnedOntoTheSpellThatMakesIt_WhichStillResolvesAndMovesOnce(int seats)
    {
        using var game = Table(seats);
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        var counter = game.Services.Stack.Top!;
        var reverberate = await ScenarioKit.Cast(game, game.Alice, "Reverberate", "RR", counter);
        var countered = game.Record<SpellCounteredEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueTargets([game.Services.Stack.Top!]);

        await game.ResolveAsync();

        countered.Select(e => (e.CounteredSpell.Card.Name, ((Majik.Core.Spells.Spell)e.CounteredSpell).IsCopy, e.Reason)).Should().Equal(
            ("Counterspell", true, SpellCounterReason.AllTargetsIllegal),
            ("Shock", false, SpellCounterReason.CounteredByEffect));
        moves.Where(m => ReferenceEquals(m.Card, reverberate)).Select(m => (m.FromZone, m.ToZone))
            .Should().Equal((ZoneType.Stack, ZoneType.Graveyard));
        game.Bob.LifeTotal.Should().Be(20);
    }

    // CR 115.7: "change the target" onto the spell that changes it. A bot saves its spell the same way.
    [Theory]
    [InlineData("Swerve", "UR", false)]
    [InlineData("Shunt", "1RR", false)]
    [InlineData("Swerve", "UR", true)]
    public async Task ACounterspellMayBeTurnedOntoTheSpellThatChangesItsTarget(string name, string mana, bool bot)
    {
        using var game = Table(2);
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await ScenarioKit.Cast(game, game.Alice, name, mana, game.Services.Stack.Top!);
        var countered = game.Record<SpellCounteredEvent>();
        if (bot) game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));
        else game.Script(game.Alice).QueueTargets([game.Services.Stack.Top!]);

        await game.ResolveAsync();

        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal);
        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 603.3: what the free cast triggers goes on the stack only once the resolution is over.
    [Theory]
    [InlineData("Unsubstantiate", null)]
    [InlineData("Drown in the Loch", 0)]
    public async Task AFactoryPoolOffersTheResolvingSpell_AndCastTriggersWaitForItToLeave(string name, int? mode)
    {
        using var game = Table(2);
        for (var i = 0; i < 9; i++) game.Place(game.Alice, "Island", ZoneType.Graveyard);
        game.Place(game.Alice, "Young Pyromancer");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var free = game.Place(game.Alice, name, ZoneType.Hand);
        var expertise = await ScenarioKit.Cast(game, game.Alice, Rishkar, CostOf(Rishkar));
        var spell = game.Services.Stack.Top!;
        var casts = game.Record<SpellCastEvent>();
        var zoneAtTrigger = new List<ZoneType>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (added.StackObject is not ISpell && casts.Count > 0) zoneAtTrigger.Add(expertise.Zone);
        });
        game.Script(game.Alice).QueueFromHand(free);
        if (mode is { } chosen) game.Script(game.Alice).QueueMode(chosen);
        game.Script(game.Alice).QueueTargets([spell]);

        await game.ResolveAsync();

        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        casts.Select(e => e.Spell.Card).Should().Equal(free);
        zoneAtTrigger.Should().Equal(ZoneType.Graveyard);
        free.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2n, 702.34a: the client's stack holds the card during the question, and no other zone does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellThatAsksIsShownOnTheStackAndNowhereElse_AndAFlashbackSpellIsExiledOnce(int seats)
    {
        using var game = Table(seats);
        var looting = game.Place(game.Alice, "Faithless Looting", ZoneType.Graveyard);
        foreach (var name in new[] { "Island", "Forest" }) game.Place(game.Alice, name, ZoneType.Library);
        game.AddMana(game.Alice, "2R");
        var moves = game.Record<CardMovedEvent>();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(looting, [], AlternativeCost:
            new Majik.Core.Costs.FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("2R"))))).Should().BeTrue();
        var entry = game.Services.Stack.TopEntryId;
        GameStateDto View() => StateSnapshotter.Snapshot(Guid.NewGuid(), 1, StepStateType.PreCombatMain, game.Alice,
            game.Players, game.Services.Stack, game.Alice);
        GameStateDto? asked = null;
        // The first card drawn is mid-resolution.
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => asked ??= View());

        await game.ResolveAsync();

        asked!.Stack.Should().ContainSingle().Which.Id.Should().Be(entry!.Value);
        asked.Players.SelectMany(p => p.Hand.Cards.Concat(p.Graveyard.Cards).Concat(p.Exile.Cards))
            .Should().NotContain(c => c.InstanceId == looting.InstanceId);
        moves.Where(m => ReferenceEquals(m.Card, looting) && m.FromZone == ZoneType.Stack).Select(m => m.ToZone)
            .Should().Equal(ZoneType.Exile);
        View().Stack.Should().BeEmpty();
    }

    [Fact]
    public async Task ABotCastsNothing_WhenEveryOfferedSpellCouldOnlyAimAtTheOneResolving()
    {
        using var game = Table(2);
        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, Rishkar, CostOf(Rishkar));
        var casts = game.Record<SpellCastEvent>();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));

        await game.ResolveAsync();

        casts.Should().BeEmpty();
        counter.Zone.Should().Be(ZoneType.Hand);
    }
}
