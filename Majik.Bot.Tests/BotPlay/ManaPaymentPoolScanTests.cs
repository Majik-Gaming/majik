using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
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
        using var limit = ManaPaymentResolver.WithOrderedSearchLimit(cap);
        string[] companions = ["Citanul Hierophants", "Fellwar Stone", "Rakdos Signet", "Graven Cairns"];
        var costs = new[] { "{B}{B}{B}{R}", "{U}{B}{R}" + new string('G', 10) }.Select(ManaCost.Parse).ToArray();
        var failures = new List<string>();
        var tested = 0;
        foreach (var row in DeckGenerator.PlayablePool(EmbeddedCardRepository.Shared))
        {
            // A modal card with a permanent face can be a permanent too.
            if (row.TypeLine.Split(" // ").All(face => face.Contains("Instant", StringComparison.Ordinal)
                || face.Contains("Sorcery", StringComparison.Ordinal))) continue;
            foreach (var own in new[] { true, false })
            {
                using var game = new TestGame();
                var examined = game.Place(own ? game.Alice : game.Bob, row.Name);
                if (examined is not Permanent permanent || !CurrentCharacteristics.IsPermanentCard(permanent)) continue;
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
                    if (states >= cap)
                        failures.Add($"{row.Name} ({(own ? "payer" : "opponent")}), {cost}: {states} states");
                }
            }
        }
        output.WriteLine($"Scanned {tested} board positions.");
        Assert.True(tested > 10_000);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
