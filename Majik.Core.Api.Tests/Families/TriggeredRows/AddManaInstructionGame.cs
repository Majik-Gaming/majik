using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Add ..." of a triggered ability: the printed mana goes to its controller alone, each time it resolves
/// (CR 106.4, 608.2c).</summary>
internal sealed class AddManaInstructionGame : TriggerInstructionGame
{
    internal override string Id => "add-mana";

    internal override IReadOnlyList<string> Words =>
        ["add {G}{G}", "add {R}{W}{B}", "add {C}{C}", "add one mana of any color", "add {R} or {G}"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var from = source.InstanceId;
        var most = game.Players.ToDictionary(seat => seat, _ => string.Empty);
        void Look()
        {
            // The mana is gone as its step ends, so it is read as each object finishes resolving.
            foreach (var seat in game.Players)
            {
                var held = AddManaSpellGame.Letters(seat.ManaPool.Units
                    .Where(unit => unit.Source.CardId == from && unit.Lasts == ManaDuration.Step).Select(unit => unit.Color));
                if (held.Length > most[seat].Length) most[seat] = held;
            }
        }

        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => Look());
        return times =>
        {
            Look();
            var expected = string.Concat(string.Concat(Enumerable.Repeat(AddManaSpellGame.Printed(words), times)).Order());
            foreach (var seat in game.Players) Assert.Equal(seat == you ? expected : string.Empty, most[seat]);
        };
    }
}
