using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using ScenarioTable = Majik.Core.Api.Tests.NodePilot.Table;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(TriggeredKeywordFamily.FamilyName)]
public sealed partial class TriggeredKeywordLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static TriggeredKeywordFamily Family => FamilyRegistry.Reader<TriggeredKeywordFamily>();
    public static IPlaysLine LineGame { get; } = new CardLineGame(Play);
    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachPrintedKeywordTriggersAndDoesWhatItSays(string card) => Play(card, Family.LinesOf(card));

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Barging Sergeant", "Mentor")]
    public Task MentorPutsACounterOnASmallerAttacker() => Fight("Barging Sergeant", "Mentor", 1, 4);

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Culling Drone", "Ingest")]
    public Task IngestExilesTheDamagedPlayersTopCard() => Fight("Culling Drone", "Ingest", 1, 4);

    [Fact]
    public Task PersistReturnsItsBearer() => Persist("Kitchen Finks", 1, 4);

    [Theory]
    [InlineData(nameof(MentorPutsACounterOnASmallerAttacker), "Barging Sergeant", "Mentor")]
    [InlineData(nameof(IngestExilesTheDamagedPlayersTopCard), "Culling Drone", "Ingest")]
    [InlineData(nameof(PersistReturnsItsBearer), "Kitchen Finks", "Persist")]
    public void ProofFailsWhenTheTriggerIsMissing(string method, string name, string keyword)
    {
        var removed = false;
        var failure = ProofCases.Run(typeof(TriggeredKeywordLinesInAGameTests).GetMethod(method)!, [], null, method, card =>
        {
            if (card is not Permanent bearer || bearer.Name != name) return;
            bearer.RemoveAbility(Assert.Single(bearer.Abilities.OfType<TriggeredAbility>(), trigger => trigger.KeywordName == keyword));
            removed = true;
        });

        Assert.True(removed);
        Assert.IsAssignableFrom<Xunit.Sdk.XunitException>(failure);
    }

    private static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var group in lines.GroupBy(line => line.Parameters))
        {
            var keyword = group.Key;
            var instances = group.Count();
            switch (keyword)
            {
                case "Undying":
                    await new UndyingLinesInAGameTests().EachNamedCardReturnsOnceWithItsCounterAlreadyPresent(name);
                    break;
                case "Melee":
                    await new MeleeFamilyInAGameTests(new NoOutput()).EveryMeleeLine_CountsThePlayersItsControllerAttacks(name);
                    break;
                case "Persist":
                    await Persist(name, instances, 2);
                    await Persist(name, instances, 4);
                    break;
                default:
                    await Fight(name, keyword, instances, 2);
                    await Fight(name, keyword, instances, 4);
                    if (keyword is "Dethrone" or "Myriad")
                        await Fight(name, keyword, instances, 4, planeswalker: true);
                    break;
            }
        }
    }

    private static async Task Persist(string name, int instances, int seats)
    {
        using var game = Table(seats);
        OtherLines.Answer(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Contains(game.Bob)
            ? [game.Bob] : request.LegalCandidates.Take(request.MinTargets).ToArray();
        var bearer = (Permanent)game.Place(game.Alice, name);
        Assert.Equal(instances, Installed(bearer, "Persist"));
        var old = bearer.Ref;
        var moves = game.Record<CardMovedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(instances, Count(firings, bearer, "Persist"));
        Assert.Single(moves, move => ReferenceEquals(move.Card, bearer) && move.ToZone == ZoneType.Battlefield);
        Assert.NotEqual(old, bearer.Ref);
        Assert.Same(game.Alice, bearer.Controller);
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
    }

    private static async Task Fight(string name, string keyword, int instances, int seats, bool planeswalker = false)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Bob;
        seats = game.Players.Count;
        var bearer = (Permanent)game.Place(you, name);
        Assert.Equal(instances, Installed(bearer, keyword));
        var walker = planeswalker ? game.Place(foe, new Planeswalker("Defending walker", "", 15)) : null;
        var attacks = new List<AttackerDeclaration> { new(bearer, (object?)walker ?? foe) };
        var script = game.Script(you);
        Permanent? pupil = null;
        if (keyword == "Mentor")
        {
            pupil = game.Place(you, new Creature("Pupil", "", 0, 4));
            attacks.Add(new(pupil, foe));
            for (var i = 0; i < instances; i++) script.QueueTargets([pupil]);
        }
        var copiesInCombat = -1;
        if (keyword == "Myriad")
        {
            var copies = (seats - 2) * instances;
            var optional = bearer.Abilities.OfType<TriggeredAbility>().Count(trigger => trigger.OptionalPrompt is not null);
            for (var i = 0; i < copies + (copies + 1) * optional; i++) script.QueueYesNo(true);
            script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                var combat = game.Game.Combat!;
                var tokens = combat.AttackingCreatures().Where(card => card.IsToken && card.Name == name).ToArray();
                copiesInCombat = tokens.Length;
                Assert.All(tokens, token => Assert.True(token.IsTapped && combat.AttackOf(token) is { Declared: false }));
                var defenders = game.Players.Where(player => player != you && player != foe)
                    .SelectMany(player => Enumerable.Repeat(player.Id, instances));
                Assert.Equal(defenders.Order(), tokens.Select(token => combat.AttackOf(token)!.Target.DefendingPlayer).Order());
                return PriorityAction.Pass;
            });
        }

        var moves = game.Record<CardMovedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var top = foe.Zones.Library.GetCards().First();
        script.QueueAttackers(eligible => new CombatPlan([.. attacks,
            .. eligible.Where(creature => CombatAbilities.MustAttackEachCombat(creature)
                && attacks.All(attack => !ReferenceEquals(attack.Attacker, creature)))
                .Select(creature => new AttackerDeclaration(creature, foe))]));
        await game.RunTurnAsync(you);

        var fired = keyword == "Dethrone" && planeswalker ? 0 : instances;
        Assert.Equal(fired, Count(firings, bearer, keyword));
        switch (keyword)
        {
            case "Dethrone":
                Assert.Equal(fired, bearer.Counters.Count(CounterType.PlusOnePlusOne));
                break;
            case "Myriad":
                Assert.Equal((seats - 2) * fired, copiesInCombat);
                Assert.Equal((seats - 2) * fired, moves.Count(move =>
                    move.ToZone == ZoneType.Exile && move.Card is Permanent { IsToken: true } && move.Card.Name == name));
                break;
            case "Mentor":
                Assert.Equal(fired, pupil!.Counters.Count(CounterType.PlusOnePlusOne));
                break;
            case "Ingest":
                Assert.Contains(top, foe.Zones.Exile.GetCards());
                break;
            default:
                Assert.Fail($"{keyword} has no game that observes what it does.");
                break;
        }
    }

    private static TestGame Table(int seats, int seed = 1)
    {
        ScenarioTable.Count();
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats == 4 ? seat : null, seed, dave: seats == 4 ? seat : null);
    }

    private static int Installed(Permanent bearer, string keyword) =>
        bearer.Abilities.OfType<TriggeredAbility>().Count(trigger => trigger.KeywordName == keyword);

    private static int Count(IEnumerable<TriggeredAbilityTriggeredEvent> firings, Permanent bearer, string keyword) =>
        firings.Count(e => e.Ability is TriggeredAbility trigger && trigger.KeywordName == keyword
            && ReferenceEquals(trigger.Source, bearer));
}
