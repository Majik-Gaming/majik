using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5000 — the family of the printed line that is wholly "Indestructible"
/// on a permanent card (CR 702.12b: a permanent with indestructible can't be
/// destroyed). Every card with a definition that prints the line is played
/// in real games: an opponent's "Destroy target permanent." is cast at it,
/// resolves, and leaves it on the battlefield, while the same spell destroys
/// the permanent beside it; a creature among them is dealt lethal damage
/// (CR 704.5g) and stays, and blocks a creature with
/// deathtouch, is dealt its damage and is not destroyed (CR 704.5h), where
/// another creature is. What tells it from hexproof, shroud and protection:
/// the spell targets it and resolves (CR 702.12 stops only destruction), and
/// "Return target permanent to its owner's hand." still takes it off the
/// battlefield. The mechanism is proved once
/// (<c>KeywordEnforcement.Combat</c>, Darksteel Citadel); the citation is
/// <c>family:indestructible(this)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("indestructible")]
public sealed class IndestructibleLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new IndestructibleLinesInAGameTests().EveryIndestructibleLine_KeepsItsPermanentFromBeingDestroyed_AndFromNothingElse(name));

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("indestructible");

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryIndestructibleLine_KeepsItsPermanentFromBeingDestroyed_AndFromNothingElse(string name)
    {
        var reading = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        var hasDeathtouch = reading.Parameters == IndestructibleFamily.WithDeathtouch;

        // "Destroy target permanent." resolves and does not move it; the permanent beside it is destroyed.
        using (var game = new TestGame())
        {
            game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 2);
            var card = (Permanent)game.Place(game.Alice, name);
            var beside = (Permanent)game.Place(game.Alice, "Grizzly Bears");

            var first = game.Place(game.Bob, "Vindicate", ZoneType.Hand);
            game.AddMana(game.Bob, "1WB");
            (await game.CastAsync(game.Bob, first, card)).Should().BeTrue(
                $"{name} is a legal target: indestructible stops destruction, not targeting (CR 702.12b, 115.1)");
            await game.ResolveAsync();
            first.Zone.Should().Be(ZoneType.Graveyard, "Vindicate resolved");
            card.Zone.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: \"destroy\" does not move it (CR 702.12b, 701.8b)");
            card.Controller.Should().Be(game.Alice);

            var second = game.Place(game.Bob, "Vindicate", ZoneType.Hand);
            game.AddMana(game.Bob, "1WB");
            (await game.CastAsync(game.Bob, second, beside)).Should().BeTrue();
            await game.ResolveAsync();
            beside.Zone.Should().Be(ZoneType.Graveyard, "Grizzly Bears beside it is destroyed by the same spell (CR 701.8a)");
            card.Zone.Should().Be(ZoneType.Battlefield);
        }

        // It still leaves the battlefield another way: indestructible is not "can't leave" (CR 702.12b).
        using (var game = new TestGame())
        {
            game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 2);
            var card = (Permanent)game.Place(game.Alice, name);
            var boomerang = game.Place(game.Bob, "Boomerang", ZoneType.Hand);
            game.AddMana(game.Bob, "UU");
            (await game.CastAsync(game.Bob, boomerang, card)).Should().BeTrue();
            await game.ResolveAsync();
            card.Zone.Should().Be(ZoneType.Hand, $"{name} is returned to its owner's hand: that is not destruction (CR 702.12b)");
        }

        // A creature: lethal damage does not destroy it (CR 704.5g, 702.12b) ...
        if (IsACreatureOnTheBattlefield(name))
        {
            using (var game = new TestGame())
            {
                game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 2);
                var card = (Permanent)game.Place(game.Alice, name);
                var toughness = card.GetEffectiveToughness();
                for (var dealt = 0; dealt < toughness; dealt += 3)
                {
                    var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
                    game.AddMana(game.Bob, "R");
                    (await game.CastAsync(game.Bob, bolt, card)).Should().BeTrue();
                    await game.ResolveAsync();
                }
                card.MarkedDamage.Should().BeGreaterThanOrEqualTo(toughness, $"{name} has been dealt lethal damage");
                card.Zone.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: lethal damage does not destroy it (CR 704.5g, 702.12b)");
            }

            // ... and damage from a source with deathtouch does not either (CR 704.5h).
            foreach (var blocker in new[] { name, "Hill Giant" })
            {
                using var game = new TestGame(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library));
                var card = (Permanent)game.Place(game.Alice, blocker);
                // Only the indestructible line and the attacker's deathtouch are under test here.
                game.Services.Triggers.AddAbilitySuppression(card, ability => ReferenceEquals(ability.Source, card));
                var rats = (Permanent)game.Place(game.Bob, "Typhoid Rats");
                // A creature with shadow blocks only another one (CR 702.28b).
                if (CombatAbilities.HasShadow(card)) game.Services.Effects.Register(AbilityEffects.Grant(rats, "Shadow"));
                if (hasDeathtouch && blocker == name) game.Place(game.Alice, "Craw Wurm");
                var fought = await KeywordLines.Fight(game, game.Bob, [rats], (card, rats));
                fought.Blocked(card, rats).Should().BeTrue($"{blocker} blocks Typhoid Rats");
                fought.DealtBy(rats, card).Should().Be(1, "Typhoid Rats deals its 1 combat damage, with deathtouch");
                if (blocker == name)
                    card.Zone.Should().Be(ZoneType.Battlefield, $"{name} has indestructible: deathtouch damage does not destroy it (CR 704.5h, 702.12b)");
                else
                    card.Zone.Should().Be(ZoneType.Graveyard, "Hill Giant, dealt damage by a source with deathtouch, is destroyed (CR 704.5h)");
            }
        }

        if (hasDeathtouch)
        {
            using var game = new TestGame(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library));
            var card = (Permanent)game.Place(game.Alice, name);
            game.Place(game.Alice, "Craw Wurm");
            var large = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
            var fought = await KeywordLines.Fight(game, game.Alice, [card], (large, card));
            fought.DealtBy(card, large).Should().BeInRange(1, large.GetEffectiveToughness() - 1);
            fought.DealtBy(large, card).Should().BeGreaterThanOrEqualTo(card.GetEffectiveToughness());
            large.Zone.Should().Be(ZoneType.Graveyard);
            card.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    private static bool IsACreatureOnTheBattlefield(string name)
    {
        using var game = new TestGame();
        return ((Permanent)game.Place(game.Alice, name)).IsEffectivelyCreature();
    }
}
