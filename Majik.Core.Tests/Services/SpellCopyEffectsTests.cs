using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Services;

/// <summary>
/// #4435 — CR 707.10 / 707.10c / 702.40a: a copy of a spell has its own
/// effects, built for its own targets. A copy may choose new targets, also for a
/// spell with a generated target spec (Grapeshot's "any target"). The real-game cases are <c>StormInAGameTests</c> and
/// <c>FactorySpellsInAGameTests.SpellCopies</c>.
/// </summary>
[Trait("Category", "Guard")]
public class SpellCopyEffectsTests
{
    private readonly TestGame _game = new();
    private Majik.Core.Stack.Stack _stack => _game.Services.Stack;
    private StackResolver _resolver => _game.Services.Resolver;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private GameContext Ctx() => _game.Context();

    [Fact]
    public async Task Copy_OfACompiledTargetSpell_IsOfferedTheLivePool_AndHitsTheNewTarget()
    {
        var bear = _game.Place(_bob, new Creature("Bear", "1G", 1, 1));

        var grapeshot = _game.Place(_alice, "Grapeshot", ZoneType.Hand);

        _game.AddMana(_alice, "1R");
        (await _game.CastAsync(_alice, grapeshot, _bob)).Should().BeTrue();
        var original = _stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();

        // A copy source resolves: the copy's controller is asked for new targets.
        var copier = new RecordingAgent(bear);
        var rc = ResolutionContext.For(_alice, copier, Ctx(), null, default, sourceCard: grapeshot);
        await SpellCopier.PushCopyAsync(rc, _stack, original, _alice);

        copier.Offered.Should().NotBeNull("CR 702.40a: the copier may choose new targets for the copy");
        copier.Offered!.LegalCandidates.Should().Contain(new object[] { bear, _bob, _alice },
            "the prompt offers the pool a cast of \"any target\" would");
        copier.Offered.MinTargets.Should().Be(0, "choosing none keeps the original target");

        await _resolver.ResolveTopAsync(_stack, game: Ctx()); // the copy
        bear.Damage.Should().Be(1, "CR 707.10c: the copy acts on its new target");
        _bob.LifeTotal.Should().Be(20, "the copy does not act on the original's target");
        await _resolver.ResolveTopAsync(_stack, game: Ctx()); // the original
        _bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task CopyThatKeepsItsTarget_ActsOnIt_AndHasItsOwnEffects()
    {
        var grapeshot = _game.Place(_alice, "Grapeshot", ZoneType.Hand);
        _game.AddMana(_alice, "1R");
        (await _game.CastAsync(_alice, grapeshot, _bob)).Should().BeTrue();
        var original = _stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();

        var keeps = new ScriptedAgent();
        keeps.QueueTargets(Array.Empty<object>());
        await SpellCopier.PushCopyOfTopSpellAsync(_stack, original, Majik.Core.Decisions.AgentDecisions.Of(keeps), Ctx());
        var copy = (Majik.Core.Spells.Spell)_stack.Top!;

        copy.Effects.Should().NotBeEmpty();
        copy.Effects.Should().NotIntersectWith(original.Effects, "CR 707.10: the copy's effects are built for the copy");
        await _resolver.ResolveTopAsync(_stack, game: Ctx());
        _bob.LifeTotal.Should().Be(19, "declining keeps the original's target");
    }

    [Fact]
    public async Task KeepTargetsPolicy_CopiesForTheEffectsController_WithoutOfferingNewTargets()
    {
        var bolt = _game.Place(_alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(_alice, "R");
        _game.Script(_alice).QueueTargets([_bob]);
        (await _game.CastAsync(_alice, bolt)).Should().BeTrue();
        var original = (Majik.Core.Spells.Spell)_stack.Top!;
        original.RetargetRequests.Should().NotBeEmpty();

        var castCount = 0;
        _game.Services.EventBus.Subscribe<SpellCastEvent>(_ => castCount++);
        var copier = new RecordingAgent(_alice);
        var rc = ResolutionContext.For(_bob, copier, Ctx(), null);
        await SpellCopier.PushCopyAsync(rc, _stack, original, SpellCopyTargetPolicy.Keep, _bob);

        copier.Offered.Should().BeNull("the copying effect keeps the original target under CR 707.10");
        var copy = (Majik.Core.Spells.Spell)_stack.Top!;
        copy.Controller.Should().BeSameAs(_bob);
        copy.ChosenTargets.Should().Equal(_bob);
        original.ChosenTargets.Should().Equal(_bob);
        castCount.Should().Be(0, "putting a spell copy on the stack is not a cast");

        await _resolver.ResolveTopAsync(_stack, game: Ctx());
        _bob.LifeTotal.Should().Be(17);
        _alice.LifeTotal.Should().Be(20);
        _stack.Top.Should().BeSameAs(original);
        bolt.Owner.Should().BeSameAs(_alice);
        bolt.Zone.Should().Be(ZoneType.Stack);
    }

    [Fact]
    public async Task CopyRetarget_ThatChangesTheNumberOfTargets_KeepsTheSlot()
    {
        var grapeshot = _game.Place(_alice, "Grapeshot", ZoneType.Hand);
        _game.AddMana(_alice, "1R");
        (await _game.CastAsync(_alice, grapeshot, _bob)).Should().BeTrue();
        var original = _stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();

        // CR 707.10 / 115.7 — the number of targets is copied; two picks for a
        // one-target slot are not a legal new choice, so the slot is kept.
        var greedy = new ScriptedAgent();
        greedy.QueueTargets(new object[] { _alice, _bob });
        await SpellCopier.PushCopyOfTopSpellAsync(_stack, original, Majik.Core.Decisions.AgentDecisions.Of(greedy), Ctx());
        var copy = (Majik.Core.Spells.Spell)_stack.Top!;

        copy.ChosenTargets.Should().Equal(_bob);
        await _resolver.ResolveTopAsync(_stack, game: Ctx());
        _bob.LifeTotal.Should().Be(19);
        _alice.LifeTotal.Should().Be(20);
    }

    // CR 707.10: a copy takes over decisions and prices, but it isn't cast. Every fact of a cast is named WasCast….
    [Fact]
    public void NoFactOfTheCast_ReachesTheCopy()
    {
        var facts = typeof(Majik.Core.Spells.Spell).GetProperties()
            .Where(fact => fact.CanWrite && fact.Name.StartsWith("WasCast", StringComparison.Ordinal)).ToArray();
        facts.Should().NotBeEmpty();
        var original = _game.PushSpell(_alice, new Instant("Bolt", "R"), new Effect("nothing", _ => ValueTask.CompletedTask));
        foreach (var fact in facts) fact.SetValue(original, true);
        original.ManaSpent = Majik.Core.Mana.ManaSpent.Of(
            [new(ManaColor.Red, default, null, null, Majik.Core.Mana.ManaDuration.Step)]);

        SpellCopier.PushCopyOfTopSpell(_stack, original);

        var copy = _stack.Top.Should().BeOfType<Majik.Core.Spells.Spell>().Subject;
        copy.IsCopy.Should().BeTrue();
        facts.Where(fact => (bool)fact.GetValue(copy)!).Select(fact => fact.Name).Should().BeEmpty();
        copy.ManaSpent.IsEmpty.Should().BeTrue();
    }

    /// <summary>
    /// Guard over every copy source: an effect that copies a spell goes
    /// through <see cref="SpellCopier.PushCopyAsync"/>, which applies the effect's
    /// target policy and builds the copy's effects for its own targets. Copies are built only in
    /// <c>SpellCopier</c>.
    /// </summary>
    [Fact]
    public void EveryCopySource_GoesThroughPushCopyAsync()
    {
        var core = Path.Combine(RepoRoot(), "Majik.Core");
        var files = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "SpellCopier.cs")
            .Select(f => (Name: Path.GetFileName(f), Code: StripComments(File.ReadAllText(f))))
            .ToList();

        files.Where(f => Regex.IsMatch(f.Code, @"SpellCopier\.PushCopyOfTopSpell(Async)?\s*\("))
            .Select(f => f.Name)
            .Should().BeEmpty("a copy source calls SpellCopier.PushCopyAsync (CR 707.10c new targets, own effects)");
        files.Where(f => Regex.IsMatch(f.Code, @"(?<![.\w])IsCopy\s*=\s*true"))
            .Select(f => f.Name)
            .Should().BeEmpty("copies of spells are built only by SpellCopier");
        // The shared sources show that the search sees the call. Hand-written cards that make it come and go.
        files.Where(f => Regex.IsMatch(f.Code, @"SpellCopier\.(Try)?PushCopyAsync\s*\("))
            .Select(f => f.Name)
            .Should().Contain(["CopySpell.cs", "StormHelper.cs"]);
    }

    private static string StripComments(string code) =>
        Regex.Replace(code, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>Answers a target prompt with <paramref name="pick"/> and keeps the prompt.</summary>
    private sealed class RecordingAgent(object pick) : Majik.Core.Tests.Helpers.DelegatingAgent
    {
        public TargetRequest? Offered { get; private set; }

        public override Task<IReadOnlyList<object>> ChooseTargetsAsync(
            GameContext ctx, TargetRequest request, System.Threading.CancellationToken ct = default)
        {
            Offered = request;
            return Task.FromResult<IReadOnlyList<object>>(new[] { pick });
        }
    }
}
