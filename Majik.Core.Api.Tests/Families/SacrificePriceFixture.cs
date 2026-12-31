using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Independent witnesses for the printed count, noun and total power of a sacrifice (CR 118.3, 701.21a).</summary>
internal static partial class SacrificePriceFixture
{
    private static readonly ConditionalWeakTable<TestGame, DecisionLog> Offers = [];

    [GeneratedRegex(@"^any number of (?<noun>.+) with total power (?<power>[0-9]+) or greater$")]
    private static partial Regex Power();

    [GeneratedRegex(@"(?<=sacrifice )(?<amount>two|three|four|five|six|seven|eight|nine) (?<noun>[A-Za-z]+)")]
    private static partial Regex Several();

    internal static bool IsSelf(string price) => price is "it" or "~" || price.StartsWith("this ", StringComparison.Ordinal);

    internal static int Count(string price) => price.Split(' ', 2)[0] switch
    {
        "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7,
        "eight" => 8, "nine" => 9, "ten" => 10, _ => 1,
    };

    internal static Permanent[] Fund(TestGame game, Player payer, string price, int times = 1)
    {
        if (IsSelf(price)) return [];
        var power = Power().Match(price);
        var noun = power.Success ? power.Groups["noun"].Value : price[(price.IndexOf(' ') + 1)..];
        if (noun.StartsWith("other ", StringComparison.Ordinal)) noun = noun["other ".Length..];
        // The price witnesses start on the battlefield, outside the action the replacement should change.
        var fodder = Enumerable.Range(0, Count(price) * times)
            .Select(i => TapNouns.Fodder(game, payer, noun, i, startingToken: true)).ToArray();
        if (power.Success)
            foreach (var card in fodder)
                card.Counters.Add(CounterType.PlusOnePlusOne, int.Parse(power.Groups["power"].ValueSpan,
                    System.Globalization.CultureInfo.InvariantCulture) - 1);
        return fodder;
    }

    internal static DecisionLog Observe(TestGame game) => Offers.GetValue(game, static current =>
    {
        var log = new DecisionLog();
        log.Attach(current.Game);
        return log;
    });

    internal static void CheckPaid(TestGame game, Player payer, string price,
        IReadOnlyList<PermanentSacrificedEvent> paid, int times)
    {
        if (IsSelf(price)) times = Math.Min(1, times);
        if (!Power().IsMatch(price)) Assert.Equal(Count(price) * times, paid.Count);
        Assert.All(paid, payment =>
        {
            Assert.True(payment.Cause.IsCost);
            Assert.Same(payer, payment.SacrificingPlayer);
            if (IsSelf(price)) Assert.Same(payment.Cause.Source, payment.SacrificedCard);
        });
        var questions = Observe(game).Entries.Select(entry => entry.Decision).OfType<YesNo>()
            .Where(question => question.Offer is { OtherCosts: [Majik.Core.Costs.SacrificeFilteredCost] } offer
                && ReferenceEquals(offer.Payer, payer));
        Assert.All(questions, question =>
        {
            // A synthetic source can keep the printed self reference or name its fixture.
            // The event above proves which source was actually paid.
            var wording = price == "~" ? ": sacrifice " : $": sacrifice {price} ";
            Assert.Contains(wording, question.Offer!.Question.Replace("?", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        });
    }

    // The paid arm starts with the price already in its owner's graveyard (CR 701.21a, 111.7).
    internal static Snapshot AfterPayment(TestGame game, Snapshot before, IReadOnlySet<ICard>? sacrificed)
    {
        if (sacrificed is not { Count: > 0 }) return before;
        var paidIntoGraveyards = sacrificed.Where(card => card is Permanent { IsToken: false, Zone: ZoneType.Graveyard })
            .ToLookup(card => card.Owner, card => card.Name);
        return new([.. game.Players.Select((player, seat) => before[seat] with
        {
            Graveyard = [.. before[seat].Graveyard, .. paidIntoGraveyards[player]],
        })]);
    }

    internal static IEnumerable<string> Mutations(string line)
    {
        var changed = Several().Replace(line, match =>
            (match.Groups["amount"].Value == "two" ? "three" : "two") + " " + match.Groups["noun"].Value);
        if (changed != line) yield return changed;
        changed = line.Replace("sacrifice a Forest", "sacrifice an Island", StringComparison.Ordinal)
            .Replace("sacrifice an Island", "sacrifice a Mountain", StringComparison.Ordinal);
        if (changed != line) yield return changed;
        changed = line.Replace("sacrifice it. If you do", "sacrifice a creature. If you do", StringComparison.Ordinal);
        if (changed != line) yield return changed;
        changed = line.Replace("sacrifice this creature. If you do", "sacrifice another creature. If you do", StringComparison.Ordinal)
            .Replace("sacrifice this land. If you do", "sacrifice a land. If you do", StringComparison.Ordinal);
        if (changed != line) yield return changed;
    }
}
