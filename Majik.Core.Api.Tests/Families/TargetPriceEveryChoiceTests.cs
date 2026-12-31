using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Game.Offering;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 601.2c, 601.2f: the engine prices one target of each kind. Here every legal choice of targets is priced instead, on
/// boards of taxes, discounts, Strive and linked slots that act on each other. The spell must be offered exactly when one of
/// them can be paid, and each question must allow exactly the targets, and the number of them, that are part of such a choice.</summary>
public sealed class TargetPriceEveryChoiceTests
{
    private static readonly string[] Permanents =
    [
        "Boreal Elemental", "Sphinx of New Prahv", "Killian, Ink Duelist", "Hinata, Dawn-Crowned", "Spellwild Ouphe",
        "Elderwood Scion", "Grizzly Bears", "Hill Giant", "Fortune, Loyal Steed", "Shivan Dragon", "Air Elemental",
        "Glorious Anthem", "Sol Ring", "Elite Vanguard",
    ];

    private static readonly string[] Spells =
    [
        "Run Over", "Sick and Tired", "Titanic Brawl", "Blinding Flare", "This Town Ain't Big Enough", "Luminous Rebuke",
        "Consign to Dust", "Dragon's Prey", "Dust to Dust", "Whack", "Ride's End",
    ];

    [Fact]
    public async Task TheOfferAndEveryQuestionAgreeWithEveryChoiceOfTargets()
    {
        var random = new System.Random(7536);
        var (offered, refused) = (0, 0);
        for (var board = 0; board < 250; board++)
        {
            using var game = Table.New(atLeast: 3);
            var spell = game.Place(game.Alice, Spells[random.Next(Spells.Length)], ZoneType.Hand);
            var text = $"board {board}: {spell.Name} with {Fill(game, spell, random)}";
            var slots = game.Context().SpellDefinitions!.Invoke(spell, game.Alice)!.TargetRequests
                .Select(request => (request.MinTargets, request.MaxTargets, Live: TargetEvaluator.Candidates(
                    request.Spec, game.Context(), new TargetChooser(game.Alice, spell, SourceIsSpell: true)))).ToList();
            var payable = Choices(slots).Where(choice => CanPay(game, spell, choice)).ToList();

            var why = new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null);
            Assert.True(why is null == payable.Count > 0, $"{text}: {payable.Count} payable choices, but {why ?? "offered"}");
            if (why is not null)
            {
                refused++;
                continue;
            }

            offered++;
            var goal = payable[random.Next(payable.Count)];
            var slot = 0;
            game.Script(game.Alice).OtherTargets = request =>
            {
                var i = slot++;
                Assert.Equal(payable.SelectMany(choice => choice[i]).Cast<ICard>().Select(card => card.InstanceId).Distinct().Order(),
                    request.LegalCandidates.Cast<ICard>().Select(card => card.InstanceId).Order());
                Assert.True(payable.Max(choice => choice[i].Count) == Math.Min(request.MaxTargets, request.LegalCandidates.Count),
                    $"{text}: slot {i} asks for up to {request.MaxTargets}");
                payable.RemoveAll(choice => !choice[i].SequenceEqual(goal[i]));
                return goal[i];
            };
            Assert.True(await game.CastAsync(game.Alice, spell), text);
        }
        Assert.InRange(offered, 100, 200);
        Assert.InRange(refused, 50, 150);
    }

    private static string Fill(TestGame game, Card spell, System.Random random)
    {
        for (var i = random.Next(2, 7); i > 0; i--)
        {
            var (player, name) = (game.Players[random.Next(3)], Permanents[random.Next(Permanents.Length)]);
            // CR 704.5j would take the second one away before the question.
            if (name.Contains(',') && player.Zones.Battlefield.GetCards().Any(card => card.Name == name)) continue;
            var permanent = (Permanent)game.Place(player, name);
            if (random.Next(3) == 0) permanent.Tap();
            if (random.Next(4) == 0) permanent.Counters.Add(CounterType.PlusOnePlusOne, 1);
        }
        // From too little to more than enough, some of it in the spell's own colour.
        var cost = ManaCost.Parse(spell.ManaCost!);
        var coloured = cost.WithGeneric(0);
        var total = Math.Max(1, cost.TotalValue + random.Next(-3, 5));
        var own = Math.Min(total, coloured.TotalValue + random.Next(0, 3));
        var mana = (total > own ? $"{total - own}" : "") + new string(coloured.ToBraceString()[1], own);
        game.AddMana(game.Alice, mana);
        return $"{mana}; " + string.Join("; ", game.Players.Select(player => string.Join(", ", player.Zones.Battlefield.GetCards()
            .Select(card => card is Permanent { IsTapped: true } ? $"{card.Name} (tapped)" : card.Name))));
    }

    private static IEnumerable<List<List<object>>> Choices(IReadOnlyList<(int Min, int Max, IReadOnlyList<object> Live)> slots)
    {
        IEnumerable<List<List<object>>> choices = [[]];
        foreach (var (min, max, live) in slots)
        {
            var sets = Enumerable.Range(0, 1 << live.Count)
                .Where(bits => BitOperations.PopCount((uint)bits) is var count && count >= min && count <= max)
                .Select(bits => live.Where((_, i) => (bits >> i & 1) == 1).ToList()).ToList();
            choices = choices.SelectMany(chosen => sets.Select(set => (List<List<object>>)[.. chosen, set]));
        }
        return choices;
    }

    private static bool CanPay(TestGame game, Card spell, List<List<object>> targets)
    {
        spell.SetPendingCastTargets([.. targets]);
        try
        {
            var price = CostReduction.GetEffectiveCost(spell, game.Alice, game.Players, null, activePlayer: game.Alice);
            return new ManaAvailability(PaymentContext.For(game.Alice)).CanPayOrAnnounceManually(price, ManaSpendContext.None);
        }
        finally
        {
            spell.ClearPendingCastTargets();
        }
    }
}
