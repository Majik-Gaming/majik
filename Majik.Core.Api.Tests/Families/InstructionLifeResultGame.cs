using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static partial class InstructionLifeResultGame
{
    private const string Rider = ". You gain life equal to the life lost this way";
    internal const string Vampires = "each opponent loses life equal to the number of Vampires you control" + Rider;
    internal const string BlackDevotion = "each opponent loses X life, where X is your devotion to black" + Rider;
    internal static string Fixed(int amount) => $"each opponent loses {amount} life" + Rider;

    [GeneratedRegex(@"^each opponent loses (\d+|X|two times X) life\. You gain life equal to the life lost this way\.?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex LossThenGain();

    internal static bool Reads(string words) => words.TrimEnd('.') is Vampires or BlackDevotion || LossThenGain().IsMatch(words);

    internal static void Arrange(TestGame game, Player you, string words)
    {
        if (words.TrimEnd('.') == BlackDevotion)
        {
            game.Place(you, "Vampire Nighthawk");
            game.Place(game.Players.Last(seat => seat != you), "Vampire Nighthawk");
            return;
        }
        if (words.TrimEnd('.') != Vampires) return;
        ActivationCostGame.Typed(game, you, CardSubtype.Vampire);
        ActivationCostGame.Typed(game, you, CardSubtype.Vampire);
        ActivationCostGame.Typed(game, game.Players.Last(seat => seat != you), CardSubtype.Vampire);
    }

    internal static Action<int> Watch(TestGame game, Player you, string words, int x = 0,
        Func<Player, int, int>? expectedLoss = null)
    {
        var amount = words.TrimEnd('.') == BlackDevotion
            ? you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Sum(permanent => permanent.ManaCost.Split("{B}", StringSplitOptions.None).Length - 1)
            : words.TrimEnd('.') == Vampires
            ? you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Count(permanent => permanent.GetEffectiveSubtypes().Contains(CardSubtype.Vampire))
            : LossThenGain().Match(words).Groups[1].Value switch
            {
                "X" => x,
                "two times X" => 2 * x,
                var number => int.Parse(number, CultureInfo.InvariantCulture),
            };
        var expected = game.Players.Where(seat => game.Game.AreOpponents(you.Id, seat.Id))
            .ToDictionary(seat => seat, seat => expectedLoss?.Invoke(seat, amount) ?? amount);
        var before = game.Players.ToDictionary(seat => seat, seat => seat.LifeTotal);
        var events = game.Record<LifeChangedEvent>();
        var total = expected.Values.Sum();
        return times =>
        {
            foreach (var seat in game.Players)
                Assert.Equal(before[seat] + times * (seat == you ? total : -expected.GetValueOrDefault(seat)), seat.LifeTotal);
            var perFiring = expected.Count(pair => pair.Value > 0) + (total > 0 ? 1 : 0);
            Assert.Equal(perFiring * times, events.Count);
            foreach (var firing in events.Chunk(Math.Max(1, perFiring)))
            {
                var losses = firing[..^1].ToDictionary(change => change.Player, change => change.PreviousLife - change.NewLife);
                foreach (var (seat, loss) in expected)
                    Assert.Equal(loss, losses.GetValueOrDefault(seat));
                Assert.Same(you, firing[^1].Player);
                Assert.Equal(total, firing[^1].NewLife - firing[^1].PreviousLife);
            }
        };
    }

    internal static async Task PlaySpell(string name, string words, int seats, int x)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "BBBBBBBBBBWW");
        if (words.Contains("X", StringComparison.Ordinal)) game.Script(you).QueueX(x);
        var watch = Watch(game, you, words, x);
        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();
        watch(1);
    }

    internal static async Task PlayNamedSacrifice(TestGame game, Player you, Permanent source,
        ActivatedAbility ability, string card, string words)
    {
        var fodder = game.Place(you, card);
        var decoy = game.Place(you, "Grizzly Bears");
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "1");
        game.Script(you).QueueFromBattlefield(fodder);
        var watch = Watch(game, you, words);
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.True(source.IsTapped);
        Assert.Equal(0, you.ManaPool.Total);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(ZoneType.Battlefield, decoy.Zone);
        await game.ResolveAsync();
        watch(1);
    }
}
