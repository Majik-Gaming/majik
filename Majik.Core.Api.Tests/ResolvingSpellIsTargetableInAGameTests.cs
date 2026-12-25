using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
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
}
