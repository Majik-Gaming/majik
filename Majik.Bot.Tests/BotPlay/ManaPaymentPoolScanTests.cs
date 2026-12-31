using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.BotPlay;

[Trait("Category", "BotPlay")]
[Trait("NotAGuard", "opt-in scan of the playable pool")]
public sealed class ManaPaymentPoolScanTests(ITestOutputHelper output)
{
    [Fact]
    public void TheSearchStaysBoundedBesideEveryPlayablePermanent()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_MANA_PAYMENT_SCAN") != "1") return;
        const int cap = 1_500;
        string[] companions = ["Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns"];
        var costs = new[] { "{B}{B}{B}{R}", "{U}{B}{R}" + new string('G', 10) }.Select(ManaCost.Parse).ToArray();
        var failures = new List<string>();
        var maxSpeedCards = new HashSet<string>();
        var maxSpeedLow = long.MaxValue;
        var maxSpeedHigh = 0L;
        var tested = 0;
        var pool = DeckGenerator.PlayablePool(EmbeddedCardRepository.Shared);
        foreach (var row in pool)
        {
            // A modal card with a permanent face can be a permanent too.
            if (row.TypeLine.Split(" // ").All(face => face.Contains("Instant", StringComparison.Ordinal)
                || face.Contains("Sorcery", StringComparison.Ordinal))) continue;
            foreach (var own in new[] { true, false })
            {
                using var game = new TestGame(orderedManaSearchStateLimit: cap);
                var examined = game.Place(own ? game.Alice : game.Bob, row.Name);
                if (examined is not Permanent permanent || !CurrentCharacteristics.IsPermanentCard(permanent)) continue;
                var hasMaxSpeed = permanent.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>()
                    .Any(SpeedRules.IsMaxSpeedGrant);
                if (hasMaxSpeed) maxSpeedCards.Add(row.Name);
                permanent.ClearSummoningSickness();
                foreach (var companion in companions)
                    ((Permanent)game.Place(game.Alice, companion)).ClearSummoningSickness();
                game.Place(game.Bob, "Island");
                for (var i = 0; i < 10; i++)
                    game.Place(game.Alice, new Creature($"Creature {i}", "{1}{G}", i + 1, 2)).ClearSummoningSickness();

                tested++;
                var search = PaymentContext.For(game.Alice).Search;
                foreach (var cost in costs)
                {
                    IReadOnlyList<IReadOnlyList<IManaAbility>> options = Payment.ManaSources(game.Alice)
                        .Select(card => search.ManualAbilities(game.Alice, card, null, cost))
                        .Where(group => group.Count != 0).ToArray();
                    var before = ManaPaymentResolver.OrderedSearchStatesTotal;
                    ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
                    var states = ManaPaymentResolver.OrderedSearchStatesTotal - before;
                    if (hasMaxSpeed)
                    {
                        maxSpeedLow = Math.Min(maxSpeedLow, states);
                        maxSpeedHigh = Math.Max(maxSpeedHigh, states);
                    }
                    if (states >= cap)
                        failures.Add($"{row.Name} ({(own ? "payer" : "opponent")}), {cost}: {states} states");
                }
            }
        }
        output.WriteLine($"Scanned {tested} board positions from a pool of {pool.Count} playable cards.");
        if (maxSpeedCards.Count > 0)
            output.WriteLine($"Max speed: {maxSpeedCards.Count} cards, {maxSpeedLow}–{maxSpeedHigh} ordered states.");
        Assert.True(tested > 10_000);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
