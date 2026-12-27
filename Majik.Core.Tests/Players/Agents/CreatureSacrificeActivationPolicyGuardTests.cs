using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>
/// The class: every playable activated ability or spell whose cost sacrifices permanents the player chooses,
/// of any kind, is weighed by <see cref="CreatureSacrificeActivationPolicy"/> using <see cref="SacrificeGain"/>,
/// or by <see cref="TreasureExileActivationPolicy"/> using the payment and play options this turn.
/// One whose effect is not read counts
/// <see cref="CreatureSacrificeActivationPolicy.UnreadGain"/>, and is listed here. The list is shrink-only.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CreatureSacrificeActivationPolicyGuardTests
{
    /// <summary>Cards whose effect the policy does not read, with what it does.</summary>
    private static readonly Dictionary<string, string> NotJudged = new(StringComparer.Ordinal)
    {
    };

    /// <summary>Whether each sacrifice of the pool is judged, by card: one game per card (built as a deck builds
    /// it), with something of each kind the pool's costs name.</summary>
    private static List<(string Card, bool Judged)> Sacrifices(List<string> twice)
    {
        var repo = new EmbeddedCardRepository();
        var found = new List<(string, bool)>();
        foreach (var entity in repo.Search(q: null, implementedOnly: false, limit: 100_000))
        {
            // Playable: with a factory, or bound from its text and proved by its record.
            if (!entity.HasRules && CardImplementation.RefusalOf(entity.Name) is not null) continue;
            if (entity.OracleText?.Contains("acrifice", StringComparison.Ordinal) != true) continue;
            using var game = new TestGame();
            var alice = game.Alice;
            ICard card;
            try { card = game.Game.CreateCard(alice, entity.Name); }
            catch (ArgumentException) { continue; }
            var abilities = card.Abilities.OfType<ActivatedAbility>()
                .Where(a => a.Costs.OfType<ISacrificeChoiceCost>().Any()).ToList();
            var spell = SpellDefinitionResolverFactory.Create(repo, game.Game.Services)?.Invoke(card, alice, null)
                ?.AdditionalCostsOrEmpty.Any(c => c is ISacrificeChoiceCost and not IChooseCostOption) == true;
            if (abilities.Count == 0 && !spell) continue;
            var fodder = (Permanent)game.Place(alice, "Grizzly Bears", ZoneType.Battlefield);
            foreach (var name in new[] { "Goblin Guide", "Llanowar Elves", "Mind Stone", "Wastes", "Mountain" })
                game.Place(alice, name, ZoneType.Battlefield);
            if (spell) found.Add((entity.Name, SacrificeGain.OfSpell(card, alice, game.Players, fodder) is not null));
            if (abilities.Count == 0) continue;
            game.Place(alice, card, ZoneType.Battlefield);
            foreach (var a in abilities)
            {
                // One owner: no other policy of the bots judges what gives up a chosen permanent.
                if (TurnChangePolicy.Judges(a) || LibraryActivationPolicy.Judges(a)
                    || ProliferateActivationPolicy.OnlyProliferates(a) || GraveyardHateActivationPolicy.Judges(a))
                    twice.Add(entity.Name);
                var cost = a.Costs.OfType<ISacrificeChoiceCost>().First();
                var eligible = cost.EligiblePermanents(alice);
                // A kind the board has none of (a Food, a Desert): the effect is read with the Bears standing in.
                var byTrade = SacrificeGain.OfAbility(a, cost, alice, game.Players, eligible.Count > 0 ? eligible : [fodder])
                    is not null;
                var byPlayWindow = TreasureExileActivationPolicy.Judges(a);
                if (byTrade && byPlayWindow) twice.Add(entity.Name);
                found.Add((entity.Name, byTrade || byPlayWindow));
            }
        }
        return found;
    }

    [Fact]
    public void EverySacrificeOfAChosenPermanent_IsJudgedByThePolicy_OrListed()
    {
        var twice = new List<string>();
        var sacrifices = Sacrifices(twice);
        sacrifices.Select(x => x.Card).Should().Contain(
            ["Yawgmoth, Thran Physician", "Goblin Bombardment", "Atog", "Arcbound Ravager", "Village Rites", "Plagued Rusalka", "Bog Naughty",
                "Viscera Seer", "Umbral Collar Zealot"]);
        sacrifices.Count.Should().BeGreaterThan(130);

        twice.Should().BeEmpty("the sacrifice policy decides alone");

        var notJudged = sacrifices
            .Where(x => !x.Judged)
            .Select(x => x.Card).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();

        notJudged.Except(NotJudged.Keys).Should().BeEmpty("a sacrifice is weighed by the policy");
        NotJudged.Keys.Except(notJudged).Should().BeEmpty("a listed card now judged leaves the list (shrink-only)");
    }
}
