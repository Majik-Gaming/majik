using System.Text;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 109.5, 113.7a, 113.8 - the class behind #6956, one game per playable card whose factory read "you" from the
/// source. Bob controls the permanent and it has left before the ability resolves. The game is played twice, once
/// with Bob owning the card and once with Alice owning it: what the ability does is the same, whoever owns the source.
/// </summary>
public sealed class AbilityOfAStolenPermanentTableTests(ITestOutputHelper output)
{
    private static readonly string[] Deck =
    [
        "Forest", "Island", "Mountain", "Plains", "Swamp", "Memnite", "Ornithopter", "Llanowar Elves", "Goblin Guide",
        "Lightning Bolt", "Cranial Plating", "Glorious Anthem", "Wastes", "Raging Goblin",
    ];

    private static readonly string[] Cards = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "stolen-source-cards.txt"));

    private sealed record Way(string Name, Func<TestGame, Card, Task<bool>> Run);

    [Fact]
    public async Task WhatTheAbilityDoes_DoesNotDependOnWhoOwnsItsSource()
    {
        var covered = new SortedSet<string>(StringComparer.Ordinal);
        var uncovered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var differ = new List<string>();
        foreach (var name in Cards)
        {
            var why = "no activated, loyalty, enters or leaves ability acted in the kit";
            foreach (var way in WaysOf(name))
            {
                var mine = await Play(name, way, alicesCard: false);
                var stolen = await Play(name, way, alicesCard: true);
                if (mine.Acted is null) { why = mine.Failure ?? why; continue; }
                if (!mine.Acted.Value) continue;
                covered.Add(name);
                if (stolen.Result != mine.Result)
                    differ.Add($"{name} [{way.Name}]\n  own:    {Changed(mine.Result, stolen.Result)}\n  stolen: {Changed(stolen.Result, mine.Result)}");
            }
            if (!covered.Contains(name)) uncovered[name] = why;
        }

        output.WriteLine($"covered {covered.Count} of {Cards.Length}");
        foreach (var (name, why) in uncovered) output.WriteLine($"not covered: {name} - {why}");
        foreach (var d in differ) output.WriteLine(d);
        differ.Should().BeEmpty("\"you\" is the ability's controller, not the owner of its source");
        covered.Count.Should().BeGreaterThanOrEqualTo(Covered, "the kit reaches these cards");
    }

    /// <summary>How many of the cards the kit drives.</summary>
    private const int Covered = 106;

    private static string Changed(string of, string against) =>
        string.Join(" | ", of.Split('\n').Except(against.Split('\n')));

    private static IEnumerable<Way> WaysOf(string name)
    {
        var count = Abilities(name);
        for (var i = 0; i < count; i++)
        {
            var at = i;
            yield return new Way($"ability {at}", async (t, card) =>
            {
                var ability = Usable(card)[at];
                var acted = ability is LoyaltyAbility loyalty
                    ? await t.ActAsync(t.Bob, new PriorityAction.ActivateLoyaltyAbility(loyalty, []))
                    : await t.ActivateAsync(t.Bob, (IActivatedAbility)ability);
                if (!acted) return false;
                if (card.Zone == ZoneType.Battlefield) t.Leave(card, ZoneType.Exile);
                await t.ResolveAsync();
                return true;
            });
        }

        // Enters, then gone before anything it triggered resolves.
        yield return new Way("enters", async (t, card) =>
        {
            t.MoveOntoBattlefield(t.Bob, card);
            if (card.Zone != ZoneType.Battlefield) return false;
            t.Leave(card, ZoneType.Exile);
            await t.ResolveAsync();
            return true;
        });
        yield return new Way("dies", async (t, card) =>
        {
            t.Leave(card, ZoneType.Graveyard);
            await t.ResolveAsync();
            return true;
        });
    }

    private static List<object> Usable(Card card) =>
        card.Abilities.Where(a => a is LoyaltyAbility || a is IActivatedAbility and not IManaAbility).Cast<object>().ToList();

    private static int Abilities(string name)
    {
        using var t = Table();
        return Usable(t.Place(t.Bob, name)).Count;
    }

    private static TestGame Table() => new(new(Deck: Deck), new(Deck: Deck), new(Deck: Deck));

    private static async Task<(bool? Acted, string Result, string? Failure)> Play(string name, Way way, bool alicesCard)
    {
        try
        {
            using var t = Table();
            foreach (var player in t.Players)
            {
                var script = t.Script(player);
                script.OtherTargets = aim => aim.LegalCandidates.Take(Math.Max(1, aim.MinTargets)).ToArray();
                for (var i = 0; i < 3; i++) { script.QueueYesNo(true); script.QueueMode(0); script.QueueX(1); }
                foreach (var other in new[] { "Memnite", "Raging Goblin", "Cranial Plating", "Forest", "Mountain" })
                    ((Permanent)t.Place(player, other)).ClearSummoningSickness();
                foreach (var other in new[] { "Memnite", "Cranial Plating", "Lightning Bolt", "Forest" })
                    t.Place(player, other, ZoneType.Graveyard);
                foreach (var other in new[] { "Memnite", "Mountain", "Lightning Bolt" })
                    t.Place(player, other, ZoneType.Hand);
            }

            var entering = way.Name == "enters";
            var owner = alicesCard ? t.Alice : t.Bob;
            var card = t.Place(owner, name, entering ? ZoneType.Graveyard : ZoneType.Battlefield);
            if (!entering)
            {
                card.ChangeController(t.Bob);
                if (card is Permanent permanent)
                {
                    permanent.ClearSummoningSickness();
                    if (permanent is Planeswalker) permanent.Counters.Add(CounterType.Loyalty, 20);
                }
            }
            t.SetTurn(t.Bob);
            t.AddMana(t.Bob, "WWWWWWUUUUUUBBBBBBRRRRRRGGGGGGCCCCCCCCCC");

            var before = State(t, card);
            var acted = await way.Run(t, card);
            var after = State(t, card);
            return (acted && before != after, after, null);
        }
        catch (Exception e)
        {
            return (null, "", $"{way.Name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
        }
    }

    /// <summary>Everything but where the source itself is.</summary>
    private static string State(TestGame t, Card source)
    {
        var text = new StringBuilder();
        foreach (var player in t.Players)
        {
            text.Append($"{player.Name} life {player.LifeTotal}\n");
            Zone("hand", player.Zones.Hand.GetCards());
            Zone("library", player.Zones.Library.GetCards());
            Zone("graveyard", player.Zones.Graveyard.GetCards());
            Zone("exile", player.Zones.Exile.GetCards());
            Zone("battlefield", player.Zones.Battlefield.GetCards());

            void Zone(string zone, IEnumerable<ICard> cards)
            {
                var names = cards.Where(c => !ReferenceEquals(c, source)).Select(Show);
                if (zone != "library") names = names.Order(StringComparer.Ordinal);
                text.Append($"{player.Name} {zone}: {string.Join(", ", names)}\n");
            }
        }
        return text.ToString();

        static string Show(ICard card) => card is Permanent { Zone: ZoneType.Battlefield } p
            ? $"{p.Name}{(p.IsTapped ? " tapped" : "")}{(p is Creature c ? $" {c.Power}/{c.Toughness}" : "")}{string.Concat(p.Counters.All.Where(k => k.Value > 0).Select(k => $" {k.Key}={k.Value}"))} by {p.Controller?.Name}"
            : card.Name;
    }
}
