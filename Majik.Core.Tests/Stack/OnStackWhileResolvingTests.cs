using System.Text.RegularExpressions;
using FluentAssertions;

using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Stack;

/// <summary>CR 608.2n — the resolving object is still on the stack: <c>Stack.OnStack</c>.</summary>
[Trait("Category", "Guard")]
public sealed class OnStackWhileResolvingTests
{
    [Fact]
    public void TheResolvingSpellKeepsItsPlace_UntilItsCardHasLeft()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Shock", ZoneType.Stack);
        var above = game.Place(game.Alice, "Opt", ZoneType.Stack);
        var stack = game.Services.Stack;
        var below = game.PushSpell(game.Alice, game.Place(game.Alice, "Divination", ZoneType.Stack));
        var spell = game.PushSpell(game.Alice, card);
        stack.Pop();
        stack.CurrentlyResolving = spell;
        stack.CurrentlyResolvingEntryId = spell.Id;
        stack.CurrentlyResolvingIndex = 1;
        var later = game.PushSpell(game.Alice, above);

        stack.OnStack().Should().Equal(below, spell, later);
        stack.OnStackEntryIds().Should().Equal(below.Id, spell.Id, later.Id);
        stack.GetAll().Should().Equal(below, later);
        stack.IsResolving(spell).Should().BeTrue();
        stack.IsResolving(later).Should().BeFalse();
        stack.Contains(spell).Should().BeTrue();

        Majik.Core.Spells.SpellStackExit.MoveWithoutEvents(card, ZoneType.Exile);

        stack.OnStack().Should().Equal(below, later);
        stack.IsResolving(spell).Should().BeFalse();
        stack.Contains(spell).Should().BeFalse();
    }

    // A counter effect takes an entry from below itself; what is cast next still goes above it.
    [Fact]
    public void TheResolvingObjectKeepsItsPlace_WhenAnEntryBelowIsCountered()
    {
        using var game = new TestGame();
        var stack = game.Services.Stack;
        var gone = game.PushSpell(game.Alice, game.Place(game.Alice, "Divination", ZoneType.Stack));
        var below = game.PushSpell(game.Alice, game.Place(game.Alice, "Opt", ZoneType.Stack));
        var spell = Resolving(game, game.Alice, "Shock");

        stack.Remove(gone).Should().BeTrue();
        var later = game.PushSpell(game.Alice, game.Place(game.Alice, "Shock", ZoneType.Stack));

        stack.OnStack().Should().Equal(below, spell, later);
        stack.OnStackEntryIds().Should().Equal(below.Id, spell.Id, later.Id);
        stack.Remove(later).Should().BeTrue();
        stack.OnStack().Should().Equal(below, spell);
    }

    [Fact]
    public void WhatAPlayerWhoLeftControls_IsNoLongerOnTheStack()
    {
        using var game = new TestGame(carol: new TestSeat());
        var spell = Resolving(game, game.Bob, "Shock");
        game.Services.Stack.OnStack().Should().Equal(spell);

        game.Bob.HasLost = true;

        game.Services.Stack.OnStack().Should().BeEmpty("CR 800.4a");
        game.Services.Stack.Contains(spell).Should().BeFalse();
    }

    private static Majik.Core.Spells.Spell Resolving(TestGame game, Majik.Core.Players.Player player, string name)
    {
        var stack = game.Services.Stack;
        var spell = game.PushSpell(player, game.Place(player, name, ZoneType.Stack));
        stack.CurrentlyResolvingIndex = stack.Count - 1;
        stack.Pop();
        stack.CurrentlyResolving = spell;
        stack.CurrentlyResolvingEntryId = spell.Id;
        return spell;
    }

    // A target is chosen from what is on the stack, not from what waits to resolve.
    [Fact]
    public void NoTargetPoolReadsOnlyWhatWaitsToResolve()
    {
        var waitingOnly = new Regex(@"\b(?:ctx|view\.Game|view\.AsViewer)\.Stack\.GetAll\(\)");
        var root = Path.Combine(RepositoryRoot(), "Majik.Core");
        var readers = new[] { "CardData", "Targeting", "Definitions" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            .Where(file => waitingOnly.IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);

        readers.Should().BeEmpty("a target pool reads Stack.OnStack() (CR 608.2n)");
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Majik.sln"))) folder = folder.Parent;
        return folder!.FullName;
    }
}
