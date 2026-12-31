using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.2e, 608.2h, 701.26a. The original host taps once and is still the referent after the Aura moves.</summary>
internal static class WatchedTapPrintedGame
{
    internal static bool Knows(string line) => line.Split(", ", 2) is [var head, var words]
        && head is "When enchanted land becomes tapped" or "When enchanted permanent becomes tapped"
            or "Whenever enchanted land becomes tapped" or "Whenever enchanted creature becomes tapped"
            or "Whenever equipped creature becomes tapped"
        && (words is "destroy it." or "put a -0/-2 counter on it."
            || words.StartsWith("its controller mills ", StringComparison.Ordinal)
            || words.StartsWith("its controller loses ", StringComparison.Ordinal)
            || words.EndsWith("damage to that land's controller.", StringComparison.Ordinal)
            || words.EndsWith("damage to that creature's controller.", StringComparison.Ordinal)
            || words.StartsWith("it deals ", StringComparison.Ordinal) && words.EndsWith("damage to each opponent.", StringComparison.Ordinal));

    internal static Task PlayReading(TestGame game, string line, TriggeredAbilityDef? frame, bool sourceLeaves, bool doubled) =>
        Play(game, game.Alice, line, "Forest", host =>
        {
            var builder = Equipment(line) ? CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment)
                : CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(Land(line)
                        ? EnchantCreatureFamily.Host.Land : EnchantCreatureFamily.Host.Creature));
            if (frame is not null) builder.WithAbility(frame);
            var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(builder.Build(), game.Alice));
            source.AttachTo(host);
            return source;
        }, sourceLeaves, doubled);

    internal static Task PlayCard(TestGame game, Table at, string card, string line)
    {
        var enchant = AuraEnchant.Clause(EmbeddedCardRepository.Shared.GetByName(card)?.OracleText);
        var land = enchant is "Plains" or "Island" or "Swamp" or "Mountain" or "Forest" ? enchant : "Forest";
        return Play(game, at.You, line, land, host =>
        {
            if (!Equipment(line))
                return AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, host, textRoute: false);
            var source = at.Put(card);
            source.AttachTo(host);
            return source;
        });
    }

    private static bool Equipment(string line) => line.StartsWith("Whenever equipped", StringComparison.Ordinal);
    private static bool Land(string line) => line.StartsWith("When enchanted land ", StringComparison.Ordinal)
        || line.StartsWith("Whenever enchanted land ", StringComparison.Ordinal);

    private static async Task Play(TestGame game, Player you, string line, string landName,
        Func<Permanent, Permanent> put, bool sourceLeaves = false, bool doubled = false)
    {
        var foe = game.Players.Last(seat => seat != you);
        var owner = doubled ? you : foe;
        if (doubled) game.Place(owner, "Doubling Season");
        var host = Land(line) ? (Permanent)game.Place(owner, landName)
            : new WatchedCreatureFixtures.Creature(Toughness: 8).Place(game, owner);
        var other = Land(line) ? (Permanent)game.Place(foe, landName)
            : new WatchedCreatureFixtures.Creature(Toughness: 8).Place(game, foe);
        var source = put(host);
        var words = line[(line.IndexOf(", ", StringComparison.Ordinal) + 2)..].Split(' ');
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();
        var hits = game.Record<DamageDealtEvent>();
        var library = owner.Zones.Library.CardsView.Count;
        var power = host.IsEffectivelyCreature() ? host.GetEffectivePower() : 0;
        var toughness = host.IsEffectivelyCreature() ? host.GetEffectiveToughness() : 0;
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(other, foe));
            Assert.True(Fx.Tap(host, foe));
            Assert.False(Fx.Tap(host, foe)); // Hawkeye's Bow release note: an attempted second tap does not trigger.
            if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        }
        await game.ResolveAsync();

        if (words[0] == "destroy")
            Assert.Equal(ZoneType.Graveyard, host.Zone);
        else if (words[0] == "put")
        {
            var count = doubled ? 2 : 1;
            Assert.Equal(count, host.Counters.Count(CounterType.MinusZeroMinusTwo));
            Assert.Equal(power, host.GetEffectivePower());
            Assert.Equal(toughness - 2 * count, host.GetEffectiveToughness());
        }
        else if (words[2] == "mills")
            Assert.Equal(library - LineText.NumberOf(words[3]), owner.Zones.Library.CardsView.Count);
        else
        {
            var damage = words[1] == "deals";
            var amount = int.Parse(words[damage ? 2 : 3], System.Globalization.CultureInfo.InvariantCulture);
            for (var seat = 0; seat < game.Players.Count; seat++)
            {
                var recipient = Equipment(line) ? game.Players[seat] != you : game.Players[seat] == owner;
                Assert.Equal(life[seat] - (recipient ? amount : 0), game.Players[seat].LifeTotal);
            }
            Assert.Equal(damage ? Equipment(line) ? game.Players.Count - 1 : 1 : 0, hits.Count);
            Assert.All(hits, hit => Assert.Same(Equipment(line) ? host : source, hit.SourceCard));
        }
        Assert.True(other.IsPresentOnBattlefield);
        Assert.Equal(0, other.Counters.Count(CounterType.MinusZeroMinusTwo));
    }
}
