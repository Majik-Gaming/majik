using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// #6031, step 1 — last known information is kept in the order the objects left, also after some of it was
/// dropped. A record that took a dropped one's place would put a copy's records in an order that says which
/// had been there.
/// </summary>
public sealed class LastKnownStoreOrderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatLeavesAfterARecordIsDropped_ComesAfterWhatLeftBefore(bool keepOnly)
    {
        using var game = new TestGame();
        var cards = Enumerable.Range(0, 4)
            .Select(_ => (Card)game.Place(game.Alice, "Grizzly Bears"))
            .ToList();
        var objects = cards.Select(c => c.Ref).ToList();
        for (var i = 0; i < 3; i++) game.Leave(cards[i], ZoneType.Graveyard);
        var memory = game.Game.Memory;

        if (keepOnly) memory.KeepOnly(new HashSet<ObjectRef> { objects[1], objects[2] });
        else memory.ForgetFrom(objects[0]);
        game.Leave(cards[3], ZoneType.Graveyard);

        memory.DepartedNames()!.Keys.Should().Equal(objects[1], objects[2], objects[3]);
    }
}
