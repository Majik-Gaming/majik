using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5924 — the family of printed lines that are a list of keywords with prowess on a creature card (CR 702.108a: "Whenever
/// you cast a noncreature spell, this creature gets +1/+1 until end of turn"). Every card whose line the family reads is on
/// the battlefield while its controller casts a noncreature spell in a real turn: it gets one trigger for each printed
/// instance, the bonus arrives as they resolve, and it ends in cleanup (CR 514.2). The keywords beside prowess are played
/// for each reading by <see cref="ProwessProof"/> and for each card by the combat games.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ProwessKeywordFamily))]
[PlaysFamily("prowess")]
public sealed class ProwessLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("prowess");

    // The flying game declares a block the rules refuse (CR 509.1b) and asserts the refusal.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain), containedFaults: true);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryProwessLine_PumpsItsCreatureOnceForEachInstance(string name) => Plays(name, Variant.Plain);

    /// <summary>The card's game under a generated scenario: its prowess, then each keyword printed beside it.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        var keywords = Family.LinesOf(name).SelectMany(l => l.Parameters.Split(';')).ToList();
        keywords.Should().Contain("prowess");
        await CastsANoncreatureSpell(name, variant, keywords.Count(k => k == "prowess"));
        foreach (var keyword in keywords.Where(ProwessKeywordFamily.Companions.Contains).Distinct())
            await CombatKeywordLinesInAGameTests.Plays(name, keyword, variant);
    }

    private static async Task CastsANoncreatureSpell(string name, Variant variant, int instances)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var card = (Creature)table.Put(name);
        OtherLines.Answer(game, EmbeddedCardRepository.Shared.GetByName(name)!, you, table.Foe);
        var bauble = game.Place(you, "Mishra's Bauble", ZoneType.Hand);
        var fired = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Prowess" } trigger && ReferenceEquals(trigger.Source, card))
                fired.Add(trigger);
        });
        var before = (card.Power, card.Toughness);
        (int, int)? waiting = null;
        (int, int)? atEnd = null;
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(bauble, []));
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            waiting = (card.Power, card.Toughness);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            atEnd = (card.Power, card.Toughness);
            return PriorityAction.Pass;
        });

        game.Script(you).QueueAttackers(eligible =>
            eligible.Contains(card) && CombatAbilities.MustAttackEachCombat(card)
                ? AttackEachCombatInAGameTests.Attack(card, table.Foe)
                : CombatPlan.None);

        await game.RunTurnAsync(you);

        fired.Should().HaveCount(instances, $"{name} prints prowess {instances} time(s), and each triggers (CR 702.108b)");
        waiting.Should().Be(before, $"{name} is not pumped before a trigger resolves (CR 603.3)");
        atEnd.Should().Be((before.Power + instances, before.Toughness + instances),
            $"{name} gets +1/+1 for each instance until end of turn (CR 702.108a)");
        (card.Power, card.Toughness).Should().Be(before, "the bonus ends in cleanup (CR 514.2)");
    }
}
