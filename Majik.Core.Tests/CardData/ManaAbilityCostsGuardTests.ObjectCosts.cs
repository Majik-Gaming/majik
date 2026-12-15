using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed partial class ManaAbilityCostsGuardTests
{
    [Fact]
    public async Task EveryDeclaredObjectCost_IsCheckedAndPaidByTheCurrentController()
    {
        var cards = new SortedSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        var count = 0;
        foreach (var entity in Repo.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            // A factory can bind this mana line before all lines of the card are proved.
            if (!EmbeddedCardRepository.HasFactory(entity.Name)) continue;
            for (var index = 0; ; index++)
            {
                using var game = new TestGame(carol: new());
                ICard card;
                try { card = game.Game.CreateCard(game.Alice, entity.Name); }
                catch { break; }
                if (card is not Permanent source) break;
                var abilities = source.Abilities.OfType<ManaAbility>().Where(a =>
                    a.ExtraCost?.Component is ISacrificeChoiceCost or ITapChoiceCost || a.SacrificeChoiceCost is not null).ToList();
                if (index >= abilities.Count) break;
                cards.Add(entity.Name);
                count++;

                game.Place(game.Alice, source);
                source.ChangeController(game.Bob);
                source.ClearSummoningSickness();
                var ability = abilities[index];
                var label = $"{entity.Name} ({ability.ManaGenerated.ToBraceString()})";
                var withoutFodder = ability.CanActivate();
                var bystanders = Fodder(game, game.Alice).Concat(Fodder(game, game.Carol)).ToArray();
                var before = bystanders.Select(p => (p.Zone, p.IsTapped)).ToArray();
                if (ability.CanActivate() != withoutFodder)
                    failures.Add($"{label}: the owner's or third seat's permanents changed activation legality");

                var controlled = Fodder(game, game.Bob);
                if (!ability.CanActivate())
                {
                    failures.Add($"{label}: cannot activate with enough permanents under its controller");
                    continue;
                }

                var sacrifice = ability.ExtraCost?.Component as ISacrificeChoiceCost ?? ability.SacrificeChoiceCost;
                if (sacrifice is not null)
                {
                    // Skirk Prospector can sacrifice itself; choose fodder to prove
                    // another permanent controlled by Bob can pay the cost too.
                    game.Script(game.Bob).QueueChoice(candidates => candidates.OfType<Permanent>()
                        .Where(controlled.Contains).Take(sacrifice.SacrificeCount).Cast<object>().ToArray());
                }
                Assert.True(await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(source, ability)), label);

                if (game.Bob.ManaPool.Counts != ManaCounts.Of(ability.ManaGenerated)
                    || !game.Alice.ManaPool.IsEmpty || !game.Carol.ManaPool.IsEmpty)
                    failures.Add($"{label}: the controller did not receive exactly the produced mana");
                if (!before.SequenceEqual(bystanders.Select(p => (p.Zone, p.IsTapped))))
                    failures.Add($"{label}: the cost changed a permanent controlled by another player");
                if (sacrifice is not null && controlled.Count(p => p.Zone != ZoneType.Battlefield) != sacrifice.SacrificeCount)
                    failures.Add($"{label}: the controller did not sacrifice the declared number of permanents");
                if (ability.ExtraCost?.Component is ITapChoiceCost tap && tap.Requirement.Refusal(
                    game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>()
                        .Where(p => p.IsTapped && (p != source || !ability.TapsAsCost)).ToArray()) is { } refusal)
                    failures.Add($"{label}: the controller did not pay the tap requirement: {refusal}");
            }
        }

        output.WriteLine($"{count} object-cost mana abilities across {cards.Count} cards: {string.Join(", ", cards)}");
        Assert.True(cards.Count >= 9, "all nine cards with object-cost mana sources are exercised");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static Permanent[] Fodder(TestGame game, Player player) =>
    [
        .. Enumerable.Repeat("Llanowar Elves", 3).Select(n => (Permanent)game.Place(player, n)),
        .. Enumerable.Repeat("Ornithopter", 3).Select(n => (Permanent)game.Place(player, n)),
        (Permanent)game.Place(player, "Mogg Fanatic"),
        game.Place(player, TokenFactory.CreateFood(player)),
        .. Enumerable.Repeat("Grizzly Bears", 3).Select(n => (Permanent)game.Place(player, n)),
    ];
}
