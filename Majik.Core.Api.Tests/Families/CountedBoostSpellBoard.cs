using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class CountedBoostSpellBoard
{
    internal static BoardSpellGame.Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, CountedBoostWords counted)
    {
        counted.Arrange(game);
        foreach (var player in game.Players)
        {
            Put(game, player, "Witness", 12);
            game.Place(player, "Ornithopter");
            game.Place(player, "Vampire Nighthawk");
            game.Place(player, "Frost Raptor");
        }

        var words = counted.FixedWords;
        var aimed = words.Contains("target creature", StringComparison.OrdinalIgnoreCase);
        var axes = TurnChangeWords.Of(words.EndsWith("until end of turn", StringComparison.Ordinal)
            ? words : words + " until end of turn");
        var chosen = (Permanent)foe.Zones.Battlefield.GetCards().Single(c => c.Name == "Witness");
        var subjects = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature()).ToArray();
        var paidPower = counted.Noun == "the sacrificed creature's power";
        var changes = casters.Select((caster, index) => (caster, count: paidPower ? 0
            : counted.Count(game, caster, target: chosen) + (index == 1 && counted.CountsGraveyardCards ? 1 : 0))).ToArray();
        var starting = subjects.ToDictionary(creature => creature, creature =>
            (Power: creature.GetEffectivePower(), Toughness: creature.GetEffectiveToughness(),
                Trample: creature.HasEffectiveKeyword("Trample"), Reach: creature.HasEffectiveKeyword("Reach")));
        if (counted.Noun == "its power" && changes.Length == 2)
            changes[0] = (changes[0].caster, Math.Max(0, changes[0].count + axes.Power * changes[1].count));
        if (counted.CountsGraveyardCardTypes && changes is [var original, var copy])
        {
            // The copy resolves first. Its shrink can put a new card type into the original caster's graveyard.
            var deaths = subjects.Where(creature => creature.Owner == original.caster && Reaches(creature, copy.caster)
                && creature.GetEffectiveToughness() + copy.count * axes.Toughness <= 0);
            var graveyard = original.caster.Zones.Graveyard.GetCards().Concat(deaths);
            changes[0] = (original.caster, CountedBoostWords.DistinctCardTypes(graveyard));
        }

        var reaches = subjects.ToDictionary(creature => creature,
            creature => changes.Where(change => Reaches(creature, change.caster)).ToArray());

        string Expected(Permanent creature)
        {
            var applied = reaches[creature];
            var amount = paidPower ? applied.Length * ObjectAmountWitness.PaidPower(game) : applied.Sum(c => c.count);
            var before = starting[creature];
            var power = before.Power + amount * axes.Power;
            var toughness = before.Toughness + amount * axes.Toughness;
            return toughness <= 0 ? "gone" : Line(power, toughness,
                before.Trample || applied.Length > 0 && axes.Keywords.Contains("trample"),
                before.Reach || applied.Length > 0 && axes.Keywords.Contains("reach"));
        }

        string ExpectedBoard() => string.Join(", ", subjects.Select(Expected));

        bool Reaches(Permanent creature, Player caster)
        {
            if (aimed) return ReferenceEquals(creature, chosen);
            if (words.Contains("you control get", StringComparison.OrdinalIgnoreCase) && creature.Controller != caster) return false;
            return !(words.Contains("nonartifact", StringComparison.OrdinalIgnoreCase)
                    && CurrentCharacteristics.HasType(creature, CardType.Artifact)
                || words.Contains("nonsnow", StringComparison.OrdinalIgnoreCase)
                    && CurrentCharacteristics.HasSupertype(creature, CardSupertype.Snow)
                || words.Contains("non-Vampire", StringComparison.OrdinalIgnoreCase)
                    && CurrentCharacteristics.HasSubtype(creature, CardSubtype.Vampire));
        }

        return new(() => string.Join(", ", subjects.Select(Seen)), paidPower ? "" : ExpectedBoard())
        {
            ExpectedAfterPayment = paidPower ? ExpectedBoard : null,
            Chosen = aimed ? [chosen] : [],
            Named = aimed ? subjects : null,
            Then = () =>
            {
                var late = Put(game, casters[0], "Late witness", 12);
                Assert.Equal(Line(3, 12, false, false), Seen(late));
                return Task.CompletedTask;
            },
        };
    }

    private static Permanent Put(TestGame game, Player player, string name, int toughness) =>
        (Permanent)game.Place(player, DefinitionBuild.Build(CardDefinition.Creature(name, "{2}", 3, toughness).Build(), player));

    private static string Seen(Permanent creature) => creature.IsPresentOnBattlefield
        ? Line(creature.GetEffectivePower(), creature.GetEffectiveToughness(),
            creature.HasEffectiveKeyword("Trample"), creature.HasEffectiveKeyword("Reach"))
        : "gone";

    private static string Line(int power, int toughness, bool trample, bool reach) => $"{power}/{toughness}:{trample}:{reach}";
}
