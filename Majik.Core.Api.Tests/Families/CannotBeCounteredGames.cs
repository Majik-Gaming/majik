using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every way these games try to counter a spell (CR 701.6a): the caster's own counterspell, an opponent's,
/// "counter unless its controller pays" with nothing left to pay, and ward where the spell targets a warded permanent.</summary>
internal static class CannotBeCounteredGames
{
    /// <summary>Permanents with ward of the other seat: a green creature of mana value 2, a blue one that flies, an
    /// artifact creature. A spell that targets one is countered by ward unless its controller pays (CR 702.21a).</summary>
    /// <summary>Creatures for a spell to target under ward: any, a white flyer, an artifact.</summary>
    public static readonly string[] Warded = ["Grizzly Bears", "Serra Angel", "Ornithopter"];

    /// <summary>The creature with ward {2} from a proved card's static (CR 702.21a), so the ward really triggers.</summary>
    public static Permanent Ward(TestGame game, Player controller, string creature)
    {
        var warded = (Permanent)game.Place(controller, creature);
        ((Permanent)game.Place(controller, "Sheltered by Ghosts")).AttachTo(warded);
        return warded;
    }

    public static async Task<Spell> Cast(TestGame game, Player player, ICard card, string mana, params object[] targets)
    {
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue("{0} is cast", card.Name);
        return (Spell)game.Services.Stack.Top!;
    }

    /// <summary>With <paramref name="spell"/> on the stack: the three counterspells, then the stack resolves.
    /// True when the spell was countered.</summary>
    public static async Task<bool> CounterEveryWay(TestGame game, Player caster, Player opponent, Spell spell)
    {
        var countered = game.Record<SpellCounteredEvent>();
        var from = countered.Count;
        var tries = new List<Card>();
        foreach (var (player, name, mana) in new[]
        {
            (caster, "Counterspell", "UU"), (opponent, "Counterspell", "UU"), (opponent, "Mana Leak", "1U"),
        })
        {
            var counter = game.Place(player, name, ZoneType.Hand);
            tries.Add(counter);
            await Cast(game, player, counter, mana, spell);
        }

        // A caster with mana left over from casting is asked to pay, and declines (CR 118.12).
        for (var i = 0; i < 4; i++) game.Script(caster).QueueYesNo(false);
        await game.ResolveAsync();
        tries.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard, "each counter resolved (CR 608.2c)");
        return countered.Skip(from).Any(e => ReferenceEquals(e.CounteredSpell, spell));
    }
}
