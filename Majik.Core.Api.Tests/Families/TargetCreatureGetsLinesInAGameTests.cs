using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5000 — the family of an instant's or sorcery's printed line that is
/// wholly "Target creature gets +N/+M until end of turn." (either sign;
/// CR 613.4c, 611.2a, 514.2). Every card with a definition that prints the
/// line is played in real games. Cast from lands in its controller's main
/// phase at a 7/6 creature, the creature has exactly the changed power and
/// toughness, still has them in the end step, and has its printed ones
/// again after the cleanup step; the creature beside it never changes. Cast
/// at an opponent's 1/1, a line that takes toughness away puts it into the
/// graveyard with no damage dealt (CR 704.5f), and one that does not leaves
/// it on the battlefield, changed: any creature is a target, whoever
/// controls it. The targets the game offers are the creatures and nothing
/// else, no player and no land (CR 115.1). What a
/// second line adds under its own condition (landfall, morbid) is that
/// line's proof; these games do not meet the condition. The citation is
/// <c>family:target-creature-gets(+3/+3)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("target-creature-gets")]
public sealed class TargetCreatureGetsLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Agony Warp"] = "#5393 it prints the line more than once: one spell with a target for each paragraph",
        ["Bounty of Might"] = "#5393 it prints the line more than once: one spell with a target for each paragraph",
        ["Martial Glory"] = "#5393 it prints the line more than once: one spell with a target for each paragraph",
        ["Seeds of Strength"] = "#5393 it prints the line more than once: one spell with a target for each paragraph",
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("target-creature-gets");

    public static IPlaysLine LineGame => CardLineGame.OfCard(
        name => new TargetCreatureGetsLinesInAGameTests().EveryTargetCreatureGetsLine_ChangesPowerAndToughnessUntilEndOfTurn(name));

    public static TheoryData<string> Cards() => Family.Cards();

    private const string Big = "Scaled Wurm";   // 7/6
    private const string Small = "Memnite";     // 1/1
    private static readonly (string Name, int Power, int Toughness) Huge = ("Impervious Greatwurm", 16, 16);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryTargetCreatureGetsLine_ChangesPowerAndToughnessUntilEndOfTurn(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var line in Family.LinesOf(name))
            await Play(row, line);
    }

    private static async Task Play(CardEntity row, FoundLine line)
    {
        var name = row.Name;
        var face = FaceCast.Printing(row, PrintedLines.Of(row)[line.Line]);
        var parts = line.Parameters.Split('/');
        var (power, toughness) = (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));

        // Through a whole turn: applied when it resolves, there in the end step, gone after cleanup.
        using (var game = new TestGame(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library)))
        {
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            foreach (var land in KeywordLines.LandsFor(face.ManaCost)) game.Place(game.Alice, land);
            var wurm = (Permanent)game.Place(game.Alice, Big);
            var beside = (Permanent)game.Place(game.Alice, Big);
            ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
            var script = game.Script(game.Alice);
            script.QueuePriorityAt(StepStateType.PreCombatMain, _ => face.Cast(card));
            script.QueueTargets([wurm]);
            (int, int)? afterMain = null, inEndStep = null;
            script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
            {
                afterMain = (wurm.GetEffectivePower(), wurm.GetEffectiveToughness());
                return new PriorityAction.PassAction();
            });
            script.QueuePriorityAt(StepStateType.End, _ =>
            {
                inEndStep = (wurm.GetEffectivePower(), wurm.GetEffectiveToughness());
                return new PriorityAction.PassAction();
            });
            var damage = game.Record<DamageDealtEvent>();

            await game.RunTurnAsync(game.Alice);

            card.Zone.Should().Be(ReboundKeywordProofTests.HandCastDestination(row),
                $"{name} was cast and resolved ({CardImplementation.RefusalOf(card)?.Reason})");
            if (6 + toughness <= 0)
            {
                // No creature of this game outlasts it: the 7/6 is put into its owner's graveyard (CR 704.5f).
                wurm.Zone.Should().Be(ZoneType.Graveyard, $"{name} gives the {Big} toughness {6 + toughness} (CR 704.5f)");
            }
            else
            {
                afterMain.Should().Be((7 + power, 6 + toughness), $"{name} gives the 7/6 {Big} {line.Parameters} (CR 613.4c)");
                inEndStep.Should().Be((7 + power, 6 + toughness), "\"until end of turn\" lasts through the end step (CR 514.2)");
                (wurm.GetEffectivePower(), wurm.GetEffectiveToughness()).Should().Be((7, 6), "the effect ends in the cleanup step (CR 514.2)");
                wurm.Zone.Should().Be(ZoneType.Battlefield);
            }
            beside.Zone.Should().Be(ZoneType.Battlefield);
            (beside.GetEffectivePower(), beside.GetEffectiveToughness()).Should().Be((7, 6), "only the target changes");
            damage.Should().BeEmpty("a change of toughness is not damage");
            (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20));
        }

        // At an opponent's 1/1: any creature is a target; toughness 0 or less is the graveyard (CR 704.5f).
        using (var game = NodePilot.Table.New(deck: KeywordLines.Library))
        {
            var card = Castable(game, row, face, out _);
            var memnite = (Permanent)game.Place(game.Bob, Small);
            var damage = game.Record<DamageDealtEvent>();
            (await face.CastAsync(game, game.Alice, card, memnite)).Should().BeTrue($"{name} is cast at an opponent's creature");
            await game.ResolveAsync();
            SpellLines.HasResolved(game, card, row);
            if (1 + toughness <= 0)
                memnite.Zone.Should().Be(ZoneType.Graveyard, $"{Small} has toughness {1 + toughness}: it is put into its owner's graveyard (CR 704.5f)");
            else
            {
                memnite.Zone.Should().Be(ZoneType.Battlefield);
                (memnite.GetEffectivePower(), memnite.GetEffectiveToughness()).Should().Be((1 + power, 1 + toughness));
                memnite.MarkedDamage.Should().Be(0);
            }
            damage.Should().BeEmpty("no damage is dealt");
        }

        // A change that kills the 7/6 shows its power on a creature that outlasts it (Eyes of the Beholder's -11).
        if (6 + toughness <= 0 && Huge.Toughness + toughness > 0)
        {
            using var game = new TestGame();
            var card = Castable(game, row, face, out _);
            var huge = (Permanent)game.Place(game.Bob, Huge.Name);
            (await face.CastAsync(game, game.Alice, card, huge)).Should().BeTrue($"{name} is cast at {Huge.Name}");
            await game.ResolveAsync();
            SpellLines.HasResolved(game, card, row);
            huge.Zone.Should().Be(ZoneType.Battlefield);
            (huge.GetEffectivePower(), huge.GetEffectiveToughness()).Should().Be(
                (Huge.Power + power, Huge.Toughness + toughness),
                $"{name} gives the {Huge.Power}/{Huge.Toughness} {Huge.Name} {line.Parameters} (CR 613.4c)");
        }

        // "Target creature": each creature, whoever controls it, and nothing
        // else; no player and no land (CR 115.1).
        using (var game = new TestGame())
        {
            var card = Castable(game, row, face, out var payment);
            var wurm = game.Place(game.Alice, Big);
            var memnite = game.Place(game.Bob, Small);
            game.Place(game.Alice, "Forest");
            game.Place(game.Bob, "Forest");
            var offered = await KeywordLines.TargetsOffered(game, () => face.CastAsync(game, game.Alice, card, wurm));
            var creatures = new List<object> { wurm, memnite };
            if (payment is Permanent { } paid && paid.IsEffectivelyCreature()) creatures.Add(paid);
            offered.Should().BeEquivalentTo(creatures, $"the creatures are the only targets for {name} (CR 115.1)");
        }
    }

    /// <summary>The card in Alice's hand with the mana of its printed cost in her pool.</summary>
    private static Card Castable(TestGame game, CardEntity row, FaceCast face, out Card? payment)
    {
        var card = game.Place(game.Alice, row.Name, ZoneType.Hand);
        payment = ScenarioKit.SupplyPrintedCastCosts(game, game.Alice, row);
        game.AddMana(game.Alice, KeywordLines.Mana(face.ManaCost));
        return card;
    }
}
