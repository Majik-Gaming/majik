using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Abilities;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class DeclaredAttackCountGames
{
    [Theory]
    [InlineData(2, 2, true, 3)]
    [InlineData(4, 2, true, 3)]
    [InlineData(4, 3, true, 3)]
    [InlineData(4, 1, true, 1)]
    [InlineData(4, 3, false, 1)]
    public async Task BorosEliteCountsItsDeclaredCompanions(int seats, int others, bool sourceAttacks, int power)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponents = game.Players.Where(player => player != you).ToArray();
        var printed = EmbeddedCardRepository.Shared.GetByName("Boros Elite")!;
        var generated = DefinitionGenerator.Generate(printed);
        Assert.True(generated.Card is not null, string.Join(", ", generated.Refusals));
        var elite = (Permanent)game.Place(you, DefinitionBuild.Build(generated.Card.Definition, you));
        elite.ClearSummoningSickness();
        var attacks = new List<(Permanent Attacker, object Defender)>();
        if (sourceAttacks) attacks.Add((elite, opponents[0]));
        for (var index = 0; index < others; index++)
        {
            var companion = (Permanent)game.Place(you, "Grizzly Bears");
            companion.ClearSummoningSickness();
            attacks.Add((companion, opponents[(index + 1) % opponents.Length]));
        }

        var late = new WatchedCreatureFixtures.Creature(Token: true).Place(game, you);
        await Declare(game, you, [.. attacks]);
        Assert.Equal(power == 3 ? 1 : 0, game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Count(firing => firing.Source == elite));
        game.Leave(attacks[^1].Attacker, ZoneType.Graveyard);
        game.Game.Combat!.PutAttacking(late, AttackTarget.Player(opponents[0]));
        await game.ResolveAsync();
        Assert.Equal(power, elite.GetEffectivePower());
    }

    [Theory]
    [InlineData(1, true, false, 1)]
    [InlineData(1, false, false, 0)]
    [InlineData(2, true, false, 0)]
    [InlineData(2, true, true, 1)]
    public async Task ADirectLoneAttackCountsOnlyThePlayerItAttacked(int sameTarget, bool direct, bool anotherPlayer, int draws)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var head = direct ? "Whenever a creature you control attacks a player alone"
            : "Whenever a creature you control attacks alone";
        var source = new WatchedCreatureFixtures.Creature().Place(game, you, TriggerProductGame.Frame(head, "draw a card"));
        var companion = Bear(game, you);
        var other = new WatchedCreatureFixtures.Creature(Keyword: "Vigilance").Place(game, you);
        var walker = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 9).Build(), game.Bob));
        var hand = you.Zones.Hand.Count;
        var otherTarget = anotherPlayer ? (object)game.Players[2] : walker;
        await Declare(game, you, (source, game.Bob), (companion, sameTarget == 2 ? game.Bob : walker), (other, otherTarget));

        var fired = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(ability => ability.Source == source).ToArray();
        Assert.Equal(draws, fired.Length);
        if (draws == 1)
        {
            var ability = Assert.Single(fired);
            Assert.Same(anotherPlayer ? otherTarget : game.Bob, ability.Firing.Attack?.Attacked);
            Assert.Same(anotherPlayer ? other : source, ability.TriggeringObject?.Card);
        }
        await game.ResolveAsync();
        Assert.Equal(hand + draws, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    [InlineData(4, false, false)]
    public async Task TacticianCountsAnotherWarrior(int seats, bool warrior, bool fires)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var source = Generated(game, "Paired Tactician");
        var companion = new WatchedCreatureFixtures.Creature(Type: warrior ? CardSubtype.Warrior : CardSubtype.Soldier)
            .Place(game, you);
        await Declare(game, you, (source, game.Bob), (companion, game.Players[^1]));
        await game.ResolveAsync();
        Assert.Equal(fires ? 1 : 0, source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task IronsoulCanTriggerWhenItsCommanderAttacksAndWhenItIsItsOwnCommander(int seats, bool isSource)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var source = Generated(game, "Ironsoul Enforcer");
        var attacker = isSource ? source : new WatchedCreatureFixtures.Creature(Commander: true).Place(game, you);
        if (isSource) game.Game.Commanders.Designate(source, you, null);
        var artifact = game.Place(you, "Sol Ring", ZoneType.Graveyard);
        game.Script(you).QueueTargets([artifact]);
        await Declare(game, you, (attacker, game.Bob));
        Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), ability => ability.Source == source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
    }

    [Theory]
    [InlineData(2, 3, 1)]
    [InlineData(4, 5, 2)]
    public async Task WholeDeclarationNamesTheAttackingPlayerOnceAtEachThreshold(int seats, int count, int draws)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var actor = game.Bob;
        var source = new WatchedCreatureFixtures.Creature().Place(game, you,
            TriggerProductGame.Frame("Whenever a player attacks with three or more creatures", "draw a card"));
        var other = new WatchedCreatureFixtures.Creature().Place(game, you,
            TriggerProductGame.Frame("Whenever a player attacks with five or more creatures", "draw a card"));
        var opponents = game.Players.Where(player => player != actor).ToArray();
        var attacks = Enumerable.Range(0, count).Select(index => (Bear(game, actor), (object)opponents[index % opponents.Length])).ToArray();
        var hand = you.Zones.Hand.Count;
        await Declare(game, actor, attacks);
        var fired = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Where(ability => ability.Source == source || ability.Source == other).ToArray();
        Assert.Equal(draws, fired.Length);
        Assert.All(fired, ability =>
        {
            Assert.Same(actor, ability.TriggeringPlayer);
            Assert.Null(ability.TriggeringObject);
        });
        await game.ResolveAsync();
        Assert.Equal(hand + draws, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    public async Task ExactlyTwoAndEmptyPreview(int count, int draws)
    {
        using var game = Seats(4);
        var you = game.Alice;
        new WatchedCreatureFixtures.Creature().Place(game, you,
            TriggerProductGame.Frame("Whenever you attack with exactly two creatures", "draw a card"));
        Assert.Empty(CombatState.PreviewDeclaration(you, CombatPlan.None));
        var hand = you.Zones.Hand.Count;
        await Declare(game, you, Enumerable.Range(0, count).Select(index => (Bear(game, you), (object)game.Players[index + 1])).ToArray());
        await game.ResolveAsync();
        Assert.Equal(hand + draws, you.Zones.Hand.Count);
    }

    private static Permanent Generated(Majik.TestSupport.TestGame game, string name)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(printed);
        Assert.True(generated.Card is not null, string.Join(", ", generated.Refusals));
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(generated.Card.Definition, game.Alice));
    }
}
