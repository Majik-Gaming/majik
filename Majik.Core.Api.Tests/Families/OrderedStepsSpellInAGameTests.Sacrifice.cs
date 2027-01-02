using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    // A sacrifice and the one thing the spell does after it.
    [GeneratedRegex(@"^(?<returns>Return target creature card from your graveyard to your hand\. )?(?<who>Target player|Target opponent|Each player|Each opponent) sacrifices (?<n>a|an|two|three|four|five) (?<what>creature|land|enchantment)s? of their choice(?: and loses (?<loses>\d) life|\. [^.]+? deals (?<damage>\d) damage to each creature|\. If you control a creature with power (?<power>\d) or greater, you gain (?<gain>\d) life|\. Bolster (?<bolster>\d)|\. Each opponent loses (?<drain>\d) life and you gain (?<back>\d) life)?\.?$")]
    private static partial Regex SacrificeThen();

    /// <summary>The named players give that many of the kind, then the rest of the spell happens to what is left
    /// (CR 608.2c, 701.21a): the damage is marked on no creature that was given up, and a condition asked after the
    /// sacrifice reads the board it left.</summary>
    private static async Task SacrificesThenDoes(string name, Match words, int seats, Func<TestGame, Card>? fromWords = null)
    {
        var count = words.Groups["n"].Value switch { "a" or "an" => 1, "two" => 2, "three" => 3, "four" => 4, _ => 5 };
        int Value(string group) => words.Groups[group].Success
            ? int.Parse(words.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        foreach (var met in words.Groups["power"].Success ? new[] { true, false } : [false])
        {
            using var game = NewGame(seats);
            var (you, foe) = (game.Alice, game.Bob);
            var kind = words.Groups["what"].Value;
            var fodder = SacrificeInstructionGame.Fodder(kind);
            foreach (var seat in game.Players) SacrificeInstructionGame.Feed(game, seat, kind, 6, count);
            // Creatures that outlive the damage, and one that does not where the fodder are lands.
            var big = words.Groups["damage"].Success
                ? game.Players.Select(seat => (Permanent)game.Place(seat, "Colossal Dreadmaw")).ToArray() : [];
            var small = words.Groups["damage"].Success
                ? game.Players.Select(seat => (Permanent)game.Place(seat, "Grizzly Bears")).ToArray() : [];
            if (met) game.Place(you, "Colossal Dreadmaw");
            var bolstered = words.Groups["bolster"].Success ? (Permanent)game.Place(you, "Grizzly Bears") : null;
            var life = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
            var who = words.Groups["who"].Value;
            var returned = words.Groups["returns"].Success ? (Card)game.Place(you, "Hill Giant", ZoneType.Graveyard) : null;
            var card = fromWords?.Invoke(game) ?? (Card)game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, Mana);
            if (returned is not null) game.Script(you).QueueTargets([returned]);
            if (who.StartsWith("Target ", StringComparison.Ordinal)) game.Script(you).QueueTargets([foe]);
            Assert.True(await game.CastAsync(you, card), $"{name} is cast");
            await game.ResolveAsync();

            bool Named(Player seat) => who switch
            {
                "Each player" => true,
                "Each opponent" => seat != you,
                _ => seat == foe,
            };
            Assert.All(game.Players, seat =>
            {
                Assert.Equal(6 - (Named(seat) ? count : 0),
                    seat.Zones.Battlefield.CardsView.Count(held => held.Name == fodder));
                var change = (seat == foe ? -Value("loses") : 0) + (seat == you && met ? Value("gain") : 0)
                    + (seat == you ? Value("back") : -Value("drain"));
                Assert.Equal(life[seat] + change, seat.LifeTotal);
            });
            Assert.All(big, creature => Assert.Equal(Value("damage"), creature.MarkedDamage));
            Assert.All(small, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
            if (bolstered is not null)
                Assert.Equal(Value("bolster"), bolstered.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(ZoneType.Graveyard, card.Zone);
            if (returned is not null) Assert.Equal(ZoneType.Hand, returned.Zone);
        }
    }
}
