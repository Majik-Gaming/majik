using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"A [noun] you control deals combat damage to a player", one by one and "one or more" (CR 510.2, 603.2c),
/// played with printed cards at two and four seats. Each draw is one resolved ability.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("how often a combat hit triggers: groups, seats, damage steps, control and no damage")]
public sealed partial class CreatureHitsAPlayerRulesTests
{
    private const string Singular = "Research Thief";
    private const string Group = "Thopter Spy Network";

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Permanent Make(TestGame game, Player owner, int power = 1, int toughness = 4, bool artifact = true,
        params string[] keywords)
    {
        var card = CardDefinition.Creature("Fixture Automaton", "", power, toughness);
        if (artifact) card = card.WithType(CardType.Artifact);
        foreach (var keyword in keywords) card = card.WithKeyword(keyword);
        var made = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
        made.ClearSummoningSickness();
        return made;
    }

    private static Permanent Watcher(TestGame game, string name)
    {
        var card = (Permanent)game.Place(game.Alice, name);
        card.ClearSummoningSickness();
        return card;
    }

    // A turn in which the attackers attack; the cards Alice draws once attackers are declared are the abilities'.
    private static async Task<int> Draws(TestGame game, Player you, params (Permanent Attacker, object At)[] attacks)
    {
        var drawn = game.Record<CardDrawnEvent>();
        var declared = 0;
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan([.. attacks.Select(a => a.At is Player player
            ? new AttackerDeclaration(a.Attacker, player)
            : new AttackerDeclaration(a.Attacker, (Permanent)a.At))]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            declared = drawn.Count;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        return drawn.Count - declared;
    }

    private static Player Foe(TestGame game) => game.Players.Last();

    // CR 510.2, 603.2c: one by one for the singular head, once for "one or more".
    [Theory]
    [InlineData(Singular, 2, 3)]
    [InlineData(Singular, 4, 3)]
    [InlineData(Group, 2, 1)]
    [InlineData(Group, 4, 1)]
    public async Task ThreeArtifactCreaturesHitOnePlayer(string name, int seats, int expected)
    {
        using var game = Seats(seats);
        Watcher(game, name);
        var foe = Foe(game);

        Assert.Equal(expected, await Draws(game, game.Alice,
            (Make(game, game.Alice), foe), (Make(game, game.Alice), foe), (Make(game, game.Alice), foe)));
    }

    // CR 603.2c: "one or more" once for each player hit.
    [Theory]
    [InlineData(Singular, 3)]
    [InlineData(Group, 2)]
    public async Task TheyHitTwoPlayers(string name, int expected)
    {
        using var game = Seats(4);
        Watcher(game, name);

        Assert.Equal(expected, await Draws(game, game.Alice,
            (Make(game, game.Alice), game.Bob), (Make(game, game.Alice), game.Bob), (Make(game, game.Alice), game.Carol!)));
    }

    // CR 510.4: each damage step is its own time.
    [Theory]
    [InlineData(Singular, 2)]
    [InlineData(Group, 2)]
    public async Task DoubleStrikeHitsInEachStep(string name, int expected)
    {
        using var game = Seats(2);
        Watcher(game, name);

        Assert.Equal(expected, await Draws(game, game.Alice,
            (Make(game, game.Alice, keywords: "Double strike"), game.Bob)));
    }

    // CR 120.8: damage that is prevented or is 0 is not dealt.
    [Theory]
    [InlineData(Singular, true)]
    [InlineData(Singular, false)]
    [InlineData(Group, true)]
    [InlineData(Group, false)]
    public async Task NoDamageNoTrigger(string name, bool prevented)
    {
        using var game = Seats(4);
        Watcher(game, name);
        if (prevented)
            using (game.Game.EnterScope()) game.Services.Replacements.Register(new PreventAllCombatDamageShield());

        Assert.Equal(0, await Draws(game, game.Alice, (Make(game, game.Alice, power: prevented ? 3 : 0), Foe(game))));
    }

    // CR 702.19b: trample damage over a blocker is combat damage to the player.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task TrampleOverABlockerHits(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);
        var attacker = Make(game, game.Alice, power: 3, keywords: "Trample");
        var blocker = Make(game, game.Bob, power: 0, toughness: 2);
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));

        Assert.Equal(1, await Draws(game, game.Alice, (attacker, game.Bob)));
    }

    // CR 120.1: a planeswalker is no player.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task HittingAPlaneswalkerIsNotHittingAPlayer(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);
        var walker = (Permanent)game.Place(game.Bob, "Jace, the Mind Sculptor");
        using (game.Game.EnterScope()) walker.Counters.Add(Majik.Core.Counters.CounterType.Loyalty, 6);

        Assert.Equal(0, await Draws(game, game.Alice, (Make(game, game.Alice), walker)));
    }

    // CR 603.2: the source is an artifact creature you control itself.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ResearchThiefHitting_TriggersItsOwnAbility(int seats)
    {
        using var game = Seats(seats);
        var thief = Watcher(game, Singular);

        Assert.Equal(1, await Draws(game, game.Alice, (thief, Foe(game))));
    }

    // CR 603.2, 704.3: the abilities look at the damage as it is dealt, before state-based actions.
    [Fact]
    public async Task TheSourceDiesInTheSameDamageStep_AndStillTriggers()
    {
        using var game = Seats(2);
        var thief = Watcher(game, Singular);
        var wall = Make(game, game.Bob, power: 9, toughness: 9, artifact: false, keywords: "Reach");
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, thief)]));

        Assert.Equal(1, await Draws(game, game.Alice, (thief, game.Bob), (Make(game, game.Alice), game.Bob)));
        Assert.NotEqual(ZoneType.Battlefield, thief.Zone);
    }

    // CR 109.5: an opponent's creature is not yours until you control it.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task OnlyCreaturesYouControlCount(string name)
    {
        using var game = Seats(4);
        Watcher(game, name);
        var theirs = Make(game, game.Bob);

        Assert.Equal(0, await Draws(game, game.Bob, (theirs, Foe(game))));

        using var taken = Seats(4);
        Watcher(taken, name);
        var borrowed = Make(taken, taken.Bob);
        using (taken.Game.EnterScope()) taken.Services.Effects.Register(ControlEffects.Gain(borrowed, taken.Alice));
        borrowed.ClearSummoningSickness();

        Assert.Equal(1, await Draws(taken, taken.Alice, (borrowed, Foe(taken))));
    }

    // CR 510.2: damage that is not combat damage is no hit.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task NoncombatDamageDoesNotTrigger(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);
        var dealer = Make(game, game.Alice);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Bob, 2, dealer, events: game.Services.EventBus);

        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    // CR 102.2, 102.3: redirected to its controller, the damage is to a player and not to an opponent.
    [Theory]
    [InlineData("Coastal Piracy", 0)]
    [InlineData("Reconnaissance Mission", 1)]
    public void ToAnOpponentIsNotToYou(string name, int expected)
    {
        using var game = Seats(4);
        Watcher(game, name);
        var dealer = Make(game, game.Alice);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Alice, 2, dealer, combat: true, events: game.Services.EventBus);

        Assert.Equal(expected, game.Services.Triggers.PendingCount);
    }

    // CR 613: what the creature is as it hits is what counts.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task AnArtifactOnlyUntilEndOfTurnCounts(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);
        var creature = Make(game, game.Alice, artifact: false);
        using (game.Game.EnterScope()) game.Services.Effects.Register(TypeEffects.AddType(creature, CardType.Artifact));

        Assert.Equal(1, await Draws(game, game.Alice, (creature, game.Bob)));
    }

    // CR 702.15, 702.80: lifelink and wither change what the damage does, not that it is dealt once.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task LifelinkAndWitherHitOnce(string name)
    {
        using var game = Seats(2);
        Watcher(game, name);

        Assert.Equal(1, await Draws(game, game.Alice,
            (Make(game, game.Alice, keywords: ["Lifelink", "Wither"]), game.Bob)));
    }

    // CR 603.3b, 800.4a: the hit player dies of the damage and the game goes on; the ability still resolves.
    [Theory]
    [InlineData(Singular)]
    [InlineData(Group)]
    public async Task ThePlayerHitLoses_AndTheAbilityStillResolves(string name)
    {
        using var game = Seats(4);
        Watcher(game, name);

        Assert.Equal(1, await Draws(game, game.Alice, (Make(game, game.Alice, power: 40), Foe(game))));
        Assert.True(Foe(game).HasLost);
    }

    // CR 603.3b: each copy of the watcher has its own ability.
    [Fact]
    public async Task TwoThievesSeeOneHitEach()
    {
        using var game = Seats(4);
        Watcher(game, Singular);
        Watcher(game, Singular);

        Assert.Equal(2, await Draws(game, game.Alice, (Make(game, game.Alice), Foe(game))));
    }
}
