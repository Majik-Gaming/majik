using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Services;

/// <summary>
/// Pays down the <c>spell-copier-distinct-copy-stack-object</c> deferral:
/// a "copy that spell" effect (CR 707.10) must put a distinct, independent
/// copy as a NEW <see cref="Majik.Core.Stack.IStackObject"/> on the stack
/// (CR 707.10). It resolves first and ceases to exist after leaving the
/// stack (CR 707.10a, 704.5e),
/// leaving the original where it was — NOT re-executing the original's
/// effects in place.
/// </summary>
public class SpellCopierStackObjectTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private Majik.Core.Spells.Spell BuildSpell(Player controller, List<string> log, string tag, object? target = null)
    {
        var instant = new Instant("Bolt", "R");
        var effect = new Effect($"verb-{tag}", ctx =>
        {
            var hit = ctx.ChosenTargets.Count > 0 && ctx.ChosenTargets[0].Count > 0
                ? ctx.ChosenTargets[0][0]?.ToString()
                : "<none>";
            log.Add($"{tag}->{hit}");
            return System.Threading.Tasks.ValueTask.CompletedTask;
        });
        var spell = _game.PushSpell(controller, instant, effect);
        if (target is not null) spell.ChosenTargets.Add(target);
        return spell;
    }

    [Fact]
    public void Copy_IsPushedAsDistinctStackObject_AboveTheOriginal()
    {
        var stack = _game.Services.Stack;
        var added = _game.Record<StackObjectAddedEvent>();

        var log = new List<string>();
        var original = BuildSpell(_alice, log, "orig", target: _bob);

        SpellCopier.PushCopyOfTopSpell(stack, original);

        // A distinct copy stack object now sits ABOVE the original (CR 707.10).
        stack.Count.Should().Be(2, "the copy is a real, distinct stack object");
        stack.Top.Should().NotBeSameAs(original, "the copy is its own IStackObject, not the original");
        added.Should().HaveCount(2, "StackObjectAddedEvent fired for both the original push and the copy");

        var copy = stack.Top.Should().BeOfType<Majik.Core.Spells.Spell>().Subject;
        copy.IsCopy.Should().BeTrue("the top object is flagged as a copy (CR 707)");
        copy.Id.Should().NotBe(original.Id, "the copy has its own identity");
        copy.Controller.Should().BeSameAs(_alice, "the copy is controlled by the copier (CR 707.10)");

        // No effects have run yet — the copy hasn't resolved.
        log.Should().BeEmpty();
    }

    // CR 707.10: a copy takes over decisions and prices, but it isn't cast. Every fact of a cast is named WasCast….
    [Fact]
    public void NoFactOfTheCast_ReachesTheCopy()
    {
        var facts = typeof(Majik.Core.Spells.Spell).GetProperties()
            .Where(fact => fact.CanWrite && fact.Name.StartsWith("WasCast", System.StringComparison.Ordinal)).ToArray();
        facts.Should().NotBeEmpty();
        var original = BuildSpell(_alice, [], "orig");
        foreach (var fact in facts) fact.SetValue(original, true);
        original.ManaSpent = Majik.Core.Mana.ManaSpent.Of(
            [new(Majik.Core.ValueObjects.ManaColor.Red, default, null, null, Majik.Core.Mana.ManaDuration.Step)]);

        SpellCopier.PushCopyOfTopSpell(_game.Services.Stack, original);

        var copy = _game.Services.Stack.Top.Should().BeOfType<Majik.Core.Spells.Spell>().Subject;
        copy.IsCopy.Should().BeTrue();
        facts.Where(fact => (bool)fact.GetValue(copy)!).Select(fact => fact.Name).Should().BeEmpty();
        copy.ManaSpent.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Copy_ResolvesFirst_ThenCeasesToExist_LeavingOriginalUntouched()
    {
        var stack = _game.Services.Stack;
        var resolver = _game.Services.Resolver;

        var log = new List<string>();
        var original = BuildSpell(_alice, log, "orig", target: _bob);

        SpellCopier.PushCopyOfTopSpell(stack, original);
        stack.Count.Should().Be(2);

        // Resolve the top (the copy) — it resolves against the original's
        // chosen targets (CR 707.10a — targets reused verbatim in v1) and then
        // ceases to exist without moving any card to a zone.
        resolver.ResolveTop(stack);

        log.Should().ContainSingle("the copy resolved its effect once")
            .Which.Should().StartWith("orig->Bob",
                "the copy resolved against the original's chosen target (CR 707.10a)");
        stack.Count.Should().Be(1, "after the copy resolves it ceases to exist; the original remains");
        stack.Top.Should().BeSameAs(original, "the original is left exactly where it was (CR 707.10)");

        // The copy resolving must NOT have dragged the original card off the
        // stack into the graveyard — the original instant is still a spell.
        original.Card.Zone.Should().NotBe(ZoneType.Graveyard,
            "resolving the copy must not move the original card to a zone");
    }

    [Fact]
    public void Copy_OfUntargetedSpell_StillResolvesOnce()
    {
        var stack = _game.Services.Stack;
        var resolver = _game.Services.Resolver;

        var log = new List<string>();
        var original = BuildSpell(_alice, log, "orig"); // no target

        SpellCopier.PushCopyOfTopSpell(stack, original);
        resolver.ResolveTop(stack);

        log.Should().ContainSingle().Which.Should().Be("orig-><none>");
        stack.Count.Should().Be(1);
    }
}
