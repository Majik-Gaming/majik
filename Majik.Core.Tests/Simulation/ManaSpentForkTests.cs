using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5665 step 1 — the mana spent to cast a spell (CR 601.2h) is the same in
/// the copy of a game the bot searches: on the spell on the stack, and on the
/// permanent it became.
/// </summary>
public sealed class ManaSpentForkTests
{
    [Fact]
    public async Task TheSpellOnTheStack_KeepsItsRecord_InTheCopy()
    {
        using var game = new TestGame();
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");
        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();
        var live = game.Services.Stack.GetAll().OfType<Spell>().Single();

        var (_, state) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Context().TurnState, game.Services.Cards);

        var copied = state.Stack!.GetAll().OfType<Spell>().Single();
        copied.Should().NotBeSameAs(live);
        copied.ManaSpent.Should().Be(live.ManaSpent);
        copied.ManaSpent.Total.Should().Be(4);
        copied.ManaSpent.OfColor(ManaColor.Red).Should().Be(2);
        copied.WasFreeCast.Should().BeFalse();
    }

    [Fact]
    public async Task ThePermanent_KeepsTheRecord_InTheCopy()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();

        var (copy, _) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Context().TurnState, game.Services.Cards);

        var copied = copy.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Single(c => c.Name == "Grizzly Bears");
        copied.Should().NotBeSameAs(bears);
        ((Card)copied).ManaSpent.Should().Be(bears.ManaSpent);
        ((Card)copied).TotalManaSpentThisCast.Should().Be(2);
    }
}
