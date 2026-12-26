using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each printed look takes one of the specified kind from the controller's library into their hand.</summary>
internal sealed partial class LookAndTakeEffectGame : TriggeredEffectGame
{
    [GeneratedRegex(@"^look at the top (?:two|three|four|five|six|seven|eight|nine|ten) cards of your library\. "
        + @"You may reveal an? (?<kind>[\p{L}]+(?: or [\p{L}]+)?) card from among them and put it into your hand\. "
        + @"Put the rest on the bottom of your library in a random order$", RegexOptions.CultureInvariant)]
    private static partial Regex PrintedLook();

    internal override string Id => "look-and-take";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", LookAndTakeInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => PrintedLook().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        Stock(game, you, Witnesses(words.OwnWords!));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var witnesses = Witnesses(words.OwnWords!);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = seat == mine ? firings : 0;
            Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Life, now[seat].Life);
            var added = now[seat].Hand.ToList();
            Assert.All(was[seat].Hand, card => Assert.True(added.Remove(card)));
            Assert.Equal(taken, added.Count);
            Assert.All(added, card => Assert.Contains(card, witnesses));
        }
    }

    internal static void Stock(TestGame game, Player player, string[] matching)
    {
        // Enough distinct objects to reach multiple firings, and an ineligible card between the candidates.
        var library = player.Zones.Library;
        foreach (var name in Enumerable.Range(0, 12).SelectMany(i => new[] { "Wastes", matching[i % matching.Length] }))
        {
            var card = game.Place(player, name, ZoneType.Library);
            library.RemoveCard(card);
            library.InsertCardAt(0, card);
        }
    }

    internal static string[] Witnesses(string words)
    {
        if (PrintedLook().Match(words) is not { Success: true } printed) return [];
        return [.. printed.Groups["kind"].Value.Split(" or ").Select(kind => kind switch
        {
            "artifact" => "Memnite",
            "enchantment" or "Aura" => "Pacifism",
            "creature" => "Hill Giant",
            "Human" => "Elite Vanguard",
            "land" => "Forest",
            "Dragon" => "Shivan Dragon",
            "Pirate" => "Sailor of Means",
            "Equipment" => "Bonesplitter",
            "Vehicle" => "Smuggler's Copter",
            "Dwarf" => "Dwarven Miner",
            _ => throw new NotSupportedException($"No library fixture for {kind}."),
        })];
    }
}
