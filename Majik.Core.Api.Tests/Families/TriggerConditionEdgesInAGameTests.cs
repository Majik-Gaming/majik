using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058, the review's cases of an intervening "if" (CR 603.4) that the condition rows' own games do not
/// play: who "you" is once the source is stolen in response, permanents that enter together, and facts of the turn from
/// before the source was there.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TriggerConditionEdgesInAGameTests
{
    // CR 603.3a, 109.5: "you" stays the player who controlled the source as it triggered.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ASourceStolenInResponse_AsksTheFirstController(int seats, bool theFirstHasIt)
    {
        using var game = Seats(seats);
        var source = Source(game, "At the beginning of your end step", "if you control an artifact, you gain 1 life");
        var relic = (Permanent)game.Place(game.Alice, "Darksteel Relic");
        if (!theFirstHasIt) game.Place(game.Bob, "Darksteel Relic");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.False(game.Services.Stack.IsEmpty);
            using (game.Game.EnterScope()) source.ChangeController(game.Bob);
            if (!theFirstHasIt) game.Leave(relic, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();

        await game.RunTurnAsync(game.Alice);

        if (theFirstHasIt) life[0]++;
        Assert.Equal(life, game.Players.Select(seat => seat.LifeTotal));
    }

    // CR 603.6a, 603.4: permanents that enter together are each there as the other's entry is judged.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoThatEnterTogether_AreEachAnotherOne(int seats)
    {
        using var game = Seats(seats);
        var squads = Enumerable.Range(0, 2).Select(_ => game.Place(game.Alice, "Resistance Squad", ZoneType.Graveyard)).ToArray();
        game.SetTurn(game.Alice);
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([.. squads.Select(squad => new ZoneMove(squad, ZoneType.Battlefield, game.Alice))]);
        await game.ResolveAsync();

        Assert.Equal(hand + 2, game.Alice.Zones.Hand.GetCards().Count());
    }

    // What entered before the card did counts, and only under your own control.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task EntriesBeforeTheCardWasThere_CountForTheirController(int seats, bool yours)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Enter(yours ? game.Alice : game.Bob, "Darksteel Relic");
        var pests = (Permanent)game.Place(game.Alice, "Pests of Honor");

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.ResolveAsync();

        Assert.Equal(yours ? 1 : 0, pests.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 508.1, 508.3: the attack that triggers it is one of the turn's attacks.
    [Theory]
    [InlineData(2, 3)]
    [InlineData(2, 2)]
    [InlineData(4, 3)]
    [InlineData(4, 2)]
    public async Task TheAttackThatTriggersIt_Counts(int seats, int attackers)
    {
        using var game = Seats(seats);
        Source(game, "Whenever you attack", "if you attacked with three or more creatures this turn, you gain 1 life");
        var raiders = Enumerable.Range(0, attackers).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        foreach (var raider in raiders) raider.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. raiders.Select(raider => new AttackerDeclaration(raider, game.Bob))]));
        game.SetTurn(game.Alice);
        var life = game.Alice.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(life + (attackers == 3 ? 1 : 0), game.Alice.LifeTotal);
    }

    // Both printed lines, each with its own condition: an Island that leaves in response stops the first and not the second.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task NoggleHedgeMage_AsksEachLineItsOwnCondition(int seats, bool anIslandLeaves)
    {
        using var game = Seats(seats);
        var islands = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Island")).ToArray();
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Mountain");
        var foe = game.Players[^1];
        var bears = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(foe, "Grizzly Bears")).ToArray();
        var script = game.Script(game.Alice);
        script.QueueTargets([bears[0], bears[1]]);
        script.QueueTargets([foe]);
        for (var i = 0; i < 2; i++) script.QueueYesNo(true);
        game.SetTurn(game.Alice);

        game.Enter(game.Alice, "Noggle Hedge-Mage");
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Equal(2, game.Services.Stack.GetAll().Count());
            if (anIslandLeaves) game.Leave(islands[0], ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal(!anIslandLeaves, bears.All(card => card.IsTapped));
        Assert.Equal(anIslandLeaves, bears.All(card => !card.IsTapped));
        Assert.Equal(18, foe.LifeTotal);
    }

    // CR 608.2h, 707.2: the copied creature left in response; the condition, about another permanent, still holds.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MirrorSigilSergeant_ThatLeft_IsCopiedAsItWas(int seats)
    {
        using var game = Seats(seats);
        var sergeant = (Permanent)game.Place(game.Alice, "Mirror-Sigil Sergeant");
        game.Place(game.Alice, "Fugitive Wizard");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.Leave(sergeant, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.Upkeep);

        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.Name == sergeant.Name);
        Assert.True(token.IsToken);
        Assert.Equal((4, 4), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.Equal(2, token.Abilities.Count);
    }

    // The lines that older reader tests refused and the product now claims, each played: the instruction happens whole while the
    // condition holds, and not at all while it does not.
    public static TheoryData<string, string, bool> OnceRefused()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var met in new[] { true, false })
        {
            data.Add("At the beginning of combat on your turn", "if creatures you control have total power 8 or greater, draw a card", met);
            data.Add("At the beginning of your end step", "if you're the monarch, create a 5/5 red Dragon creature token with flying", met);
            data.Add("At the beginning of your upkeep",
                "if you're the monarch, create a 5/5 red Dragon creature token with flying. Draw a card", met);
            data.Add("Whenever you cast a noncreature or Dragon spell",
                "if you control a Dragon, this creature deals 1 damage to each opponent", met);
            data.Add("When this creature enters", "if you control a creature with power 4 or greater, draw two cards", met);
            data.Add("When this creature enters", "if you control a creature with power 1 or less, draw a card", met);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OnceRefused))]
    public async Task ALineOnceRefused_DoesWhatItSays(string head, string words, bool met)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var frame = TriggerProductGame.Frame(head, words);
            Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
            game.SetTurn(you);
            if (words.Contains("monarch", StringComparison.Ordinal))
                using (game.Game.EnterScope()) game.Game.BecomeMonarch(met ? you : game.Bob);
            else if (met)
                game.Place(you, words.Contains("or less", StringComparison.Ordinal) ? "Fugitive Wizard" : "Shivan Dragon");
            var library = you.Zones.Library.GetCards().Count();

            var card = (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 3, 8).WithAbility(frame).Build(), you);
            if (head.StartsWith("When this", StringComparison.Ordinal))
            {
                game.Enter(you, card);
                await game.ResolveAsync();
            }
            else
            {
                game.Place(you, card);
                if (head.StartsWith("Whenever you cast", StringComparison.Ordinal))
                {
                    var relic = game.Place(you, "Darksteel Relic", ZoneType.Hand);
                    Assert.True(await game.CastAsync(you, relic));
                    await game.ResolveAsync();
                }
                else
                {
                    await game.BeginStepAsync(head.Contains("upkeep", StringComparison.Ordinal) ? StepStateType.Upkeep
                        : head.Contains("combat", StringComparison.Ordinal) ? StepStateType.BeginningOfCombat : StepStateType.End);
                    await game.ResolveAsync();
                }
            }

            var drawn = library - you.Zones.Library.GetCards().Count();
            // CR 726.2: the monarch draws at their own end step too.
            var crown = met && head.Contains("end step", StringComparison.Ordinal) ? 1 : 0;
            var expected = !met ? 0 : words.Contains("two cards", StringComparison.Ordinal) ? 2
                : words.Contains("raw a card", StringComparison.Ordinal) ? 1 : 0;
            Assert.Equal(expected + crown, drawn);
            var tokens = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(made => made.IsToken).ToArray();
            Assert.Equal(met && words.Contains("token", StringComparison.Ordinal) ? 1 : 0, tokens.Length);
            Assert.All(tokens, token => Assert.True(token is Creature && token.HasEffectiveKeyword("Flying")
                && (token.GetEffectivePower(), token.GetEffectiveToughness()) == (5, 5)));
            var hurt = met && words.Contains("damage", StringComparison.Ordinal) ? 1 : 0;
            Assert.All(game.Players.Skip(1), foe => Assert.Equal(20 - hurt, foe.LifeTotal));
            Assert.Equal(20, you.LifeTotal);
        }
    }

    private static TestGame Seats(int seats)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return seats == 2 ? new TestGame(Seat(), Seat()) : new TestGame(Seat(), Seat(), Seat(), dave: Seat());
    }

    private static Permanent Source(TestGame game, string head, string words)
    {
        var card = CardDefinition.Creature("Fixture Source", "", 2, 8).WithAbility(TriggerProductGame.Frame(head, words));
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(card.Build(), game.Alice));
    }
}
