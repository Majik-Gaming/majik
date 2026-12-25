using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Payments;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// The client asks before a single click spends another permanent
/// (<see cref="Majik.Core.Costs.ICost.SpendsOtherPermanent"/>). A cost type that says nothing does
/// not compile. A mana cost may be code instead of a cost type, so every mana ability of the pool is
/// built and asked here: one that states nothing fails.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SpendsOtherPermanentGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryActivatedAndManaAbilityOfThePool_SaysWhetherItSpendsAnotherPermanent()
    {
        var names = new EmbeddedCardRepository().SearchWithRules()
            .Select(e => e.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var silent = new SortedSet<string>(StringComparer.Ordinal);
        var byCost = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var cards = new HashSet<string>(StringComparer.Ordinal);
        var built = 0;
        var abilities = 0;
        var game = new TestGame();
        foreach (var name in names)
        {
            ICard card;
            try { card = game.Game.CreateCard(game.Alice, name); }
            catch (Exception) { continue; } // a card the engine refuses to build has no ability to click
            built++;
            foreach (var ability in card.Abilities)
            {
                switch (ability)
                {
                    case IActivatedAbility activated:
                        abilities++;
                        foreach (var cost in activated.Costs.Where(c => c.SpendsOtherPermanent(card)))
                            Count(cost.GetType().Name, name);
                        break;
                    case IManaAbility mana:
                        abilities++;
                        var asked = (ManaAbility)ManaPaymentState.BaseAbility(mana);
                        var spends = asked.SpendsOtherPermanent(card);
                        if (spends is null) silent.Add(name);
                        else if (spends.Value) Count("mana: " + asked.ExtraCost!.Component!.GetType().Name, name);
                        break;
                }
            }
            if (built % 2000 == 0) { game.Dispose(); game = new TestGame(); }
        }
        game.Dispose();

        output.WriteLine($"{built} cards built, {abilities} activated and mana abilities, {cards.Count} cards spend another permanent");
        foreach (var (cost, of) in byCost) output.WriteLine($"{cost}: {of.Count} cards, e.g. {string.Join("; ", of.Take(4))}");

        abilities.Should().BeGreaterThan(3000, "the sweep built the playable cards");
        silent.Should().BeEmpty("a mana cost written as code states SpendsOnlyItsSource, or pays through an ICost");

        void Count(string cost, string name)
        {
            cards.Add(name);
            if (!byCost.TryGetValue(cost, out var of)) byCost[cost] = of = new(StringComparer.Ordinal);
            of.Add(name);
        }
    }
}
