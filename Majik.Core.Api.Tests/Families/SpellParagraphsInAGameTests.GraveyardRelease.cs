using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpellParagraphsInAGameTests
{
    private const string Knights = "Create four 2/2 white Knight creature tokens with vigilance.";
    private const string IndestructibleWithMastery = "Spell mastery — If there are two or more instant and/or sorcery cards in your graveyard, creatures you control gain indestructible until end of turn.";
    private const string ExileIfDelirious = "Delirium — If there are four or more card types among cards in your graveyard, exile the top card of your library. You may play it until the end of your next turn.";

    internal static bool CreatesKnightsThenGrantsIndestructible(string name) => Composes(name)
        && Lines(name).Select(line => line.Text).ToArray() is [Knights, IndestructibleWithMastery];

    internal static bool DamagesThenExilesWithDelirium(string name) => Composes(name)
        && Lines(name).Select(line => line.Text).ToArray() is [var damage, ExileIfDelirious]
        && damage.EndsWith(" deals 6 damage to target creature.", StringComparison.Ordinal);

    private static Task? ResolvesWithGraveyardCount(string name, int seats, IReadOnlyList<string> lines) => lines switch
    {
        ["Exile all creatures.", "Delirium — Create a 4/4 white Angel creature token with flying if there are four or more card types among cards in your graveyard."] =>
            ExilesThenMakesAngels(name, seats),
        [Knights, IndestructibleWithMastery] =>
            MakesKnightsBeforeGrantingIndestructible(name, seats),
        [var damage, ExileIfDelirious]
            when damage.EndsWith(" deals 6 damage to target creature.", StringComparison.Ordinal) => BurnsThenExilesTop(name, seats),
        _ => null,
    };

    private static async Task BurnsThenExilesTop(string name, int seats)
    {
        foreach (var hasFourTypes in new[] { false, true })
        {
            using var game = Table.New(atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var theirCreature = game.Place(foe, "Ancient Brontodon");
            var ownCreature = game.Place(you, "Grizzly Bears");
            foreach (var stock in new[] { "Forest", "Opt", "Opt", "Grizzly Bears" })
                game.Place(you, stock, ZoneType.Graveyard);
            if (hasFourTypes) game.Place(you, "Sol Ring", ZoneType.Graveyard);
            game.Place(foe, "Sol Ring", ZoneType.Graveyard);
            var top = (Card)game.Place(you, "Island", ZoneType.Library);
            var hits = game.Record<DamageDealtEvent>();
            var dealtWhenExiled = new List<int>();
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.Card == top && move.ToZone == ZoneType.Exile)
                    dealtWhenExiled.Add(hits.Sum(hit => hit.Amount));
            });

            await ScenarioKit.Cast(game, you, name, Row(name).ManaCost!, theirCreature);
            await game.ResolveAsync();

            var hit = Assert.Single(hits);
            Assert.Same(theirCreature, hit.TargetCard);
            Assert.Equal(6, hit.Amount);
            Assert.Equal(ZoneType.Battlefield, ownCreature.Zone);
            Assert.Equal(hasFourTypes ? ZoneType.Exile : ZoneType.Library, top.Zone);
            Assert.Same(hasFourTypes ? you : null, top.RuntimeExileCastAllowedCaster);
            Assert.Equal(hasFourTypes ? new[] { 6 } : Array.Empty<int>(), dealtWhenExiled);
        }
    }

    private static async Task ExilesThenMakesAngels(string name, int seats)
    {
        foreach (var enoughTypes in new[] { false, true })
        {
            using var game = Table.New(atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var mine = game.Place(you, "Grizzly Bears");
            var theirs = game.Place(foe, "Ornithopter");
            var relic = game.Place(foe, "Sol Ring");
            foreach (var stock in new[] { "Forest", "Opt", "Opt", "Grizzly Bears" })
                game.Place(you, stock, ZoneType.Graveyard);
            if (enoughTypes) game.Place(you, "Sol Ring", ZoneType.Graveyard);
            game.Place(foe, "Sol Ring", ZoneType.Graveyard);
            var clearedAtEntry = new List<bool>();
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
                    clearedAtEntry.Add(mine.Zone == ZoneType.Exile && theirs.Zone == ZoneType.Exile);
            });

            await ScenarioKit.Cast(game, you, name, Row(name).ManaCost!);
            await game.ResolveAsync();

            // CR 608.2c, 608.2m: the creatures go first, and the sorcery is still on the stack for the count.
            Assert.Equal(ZoneType.Exile, mine.Zone);
            Assert.Equal(ZoneType.Exile, theirs.Zone);
            Assert.Equal(ZoneType.Battlefield, relic.Zone);
            var angels = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            if (enoughTypes)
            {
                var angel = Assert.Single(angels);
                Assert.True(angel.HasSubtype(CardSubtype.Angel));
                Assert.Equal((4, 4), (angel.GetEffectivePower(), angel.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasFlying(angel));
                Assert.Equal(ManaColor.White, Assert.Single(CardColors.GetColors(angel)));
                Assert.False(angel.IsTapped);
                Assert.True(Assert.Single(clearedAtEntry));
            }
            else
            {
                Assert.Empty(angels);
                Assert.Empty(clearedAtEntry);
            }
        }
    }

    private static async Task MakesKnightsBeforeGrantingIndestructible(string name, int seats)
    {
        foreach (var mastery in new[] { false, true })
        {
            using var game = Table.New(atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var mine = (Permanent)game.Place(you, "Grizzly Bears");
            var theirs = (Permanent)game.Place(foe, "Grizzly Bears");
            game.Place(you, "Opt", ZoneType.Graveyard);
            game.Place(foe, "Divination", ZoneType.Graveyard);
            if (mastery) game.Place(you, "Divination", ZoneType.Graveyard);

            await ScenarioKit.Cast(game, you, name, Row(name).ManaCost!);
            await game.ResolveAsync();

            var knights = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(4, knights.Length);
            Assert.All(knights, knight =>
            {
                Assert.True(knight.HasSubtype(CardSubtype.Knight));
                Assert.Equal((2, 2), (knight.GetEffectivePower(), knight.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasVigilance(knight));
                Assert.Equal(ManaColor.White, Assert.Single(CardColors.GetColors(knight)));
                Assert.False(knight.IsTapped);
                Assert.Equal(mastery, CombatAbilities.HasIndestructible(knight));
            });
            Assert.Equal(mastery, CombatAbilities.HasIndestructible(mine));
            Assert.False(CombatAbilities.HasIndestructible(theirs));
        }
    }
}
