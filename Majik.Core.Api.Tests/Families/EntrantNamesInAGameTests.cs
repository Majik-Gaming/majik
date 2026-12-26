using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class EntrantNamesInAGameTests
{
    private const string Project = "Guardian Project";
    private const string Bear = "Grizzly Bears";

    private static TestGame Seats(int seats, bool playersGame = false)
    {
        var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: playersGame);
        game.Place(game.Alice, "Soul Warden");
        return game;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastingTheEnchantmentAndAUniqueCreatureDrawsOnce(int seats)
    {
        using var game = Seats(seats, playersGame: true);
        var project = await ScenarioKit.Cast(game, game.Alice, Project, "GGGG");
        await game.ResolveAsync();
        project.Zone.Should().Be(ZoneType.Battlefield);

        await ScenarioKit.Cast(game, game.Alice, Bear, "GG");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Select(card => card.Name).Should().Equal(ScenarioKit.Library[0]);
        game.Alice.LifeTotal.Should().Be(21);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ATokenNamesakeCanChangeTheConditionWhileTheTriggerWaits(int seats, bool blockedAtEntry)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var model = (Permanent)game.Place(game.Bob, Bear);
        var before = blockedAtEntry ? Copy(game, model, game.Alice) : null;
        await game.ResolveAsync();

        game.Enter(game.Alice, Bear);
        StackTriggers(game);
        Firings(game, project).Should().HaveCount(blockedAtEntry ? 0 : 1);

        if (before is not null) game.Leave(before, ZoneType.Exile);
        else Copy(game, model, game.Alice);

        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(0);
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenEntryNeverTriggersEvenWithAnUnusedName(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var model = (Permanent)game.Place(game.Bob, Bear);

        Copy(game, model, game.Alice);
        StackTriggers(game);

        Firings(game, project).Should().BeEmpty();
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(0);
        game.Alice.LifeTotal.Should().Be(21);
    }

    // CR 108.2b, 111.7, 603.6a: a token in the graveyard before state-based actions is not a creature card.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenInTheGraveyardIsNotANamesakeCard(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var token = Copy(game, (Permanent)game.Place(game.Bob, Bear), game.Alice);
        await game.ResolveAsync();
        var creature = game.Place(game.Alice, Bear, ZoneType.Hand);

        game.Services.Zones.MoveCardsTo([new ZoneMove(token, ZoneType.Graveyard, game.Alice),
            new ZoneMove(creature, ZoneType.Battlefield, game.Alice)]);

        game.Alice.Zones.Graveyard.CardsView.Should().Contain(token);
        CardNames.Of(token).Should().Equal(Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ACloneUsesTheCopiedNameAndOnlyYourCreaturesAreCompared(int seats, bool ours)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var model = (Permanent)game.Place(ours ? game.Alice : game.Players[^1], Bear);
        game.Place(game.Alice, "Clone", ZoneType.Graveyard);

        var clone = await EnterClone(game, model);
        CardNames.Of(clone).Should().Equal(Bear);
        StackTriggers(game);
        Firings(game, project).Should().HaveCount(ours ? 0 : 1);
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(ours ? 0 : 1);
    }

    [Theory]
    [InlineData(2, false, false, 0)]
    [InlineData(4, false, false, 0)]
    [InlineData(2, false, true, 1)]
    [InlineData(4, false, true, 1)]
    [InlineData(2, true, false, 1)]
    [InlineData(4, true, false, 1)]
    public async Task ADeadEntrantUsesItsBattlefieldNameAndOnlyYourGraveyard(int seats, bool copied, bool theirs, int drawn)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var owner = theirs ? game.Players[^1] : game.Alice;
        var entrant = copied
            ? await EnterClone(game, (Permanent)game.Place(game.Bob, Bear))
            : (Permanent)EnterUnder(game, owner, game.Alice, Bear);
        var entered = entrant.Ref;
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();

        game.Leave(entrant, ZoneType.Graveyard);

        entrant.Ref.Should().NotBe(entered);
        owner.Zones.Graveyard.CardsView.Should().Contain(entrant);
        CardNames.Of(entrant).Should().Equal(copied ? "Clone" : Bear);
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(drawn);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AFaceDownEntrantUsesItsCurrentOrNamelessIdentity(int seats, bool turnUp)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        game.Place(game.Alice, Bear, ZoneType.Graveyard);
        Permanent ManifestBear()
        {
            var card = game.Place(game.Alice, Bear, ZoneType.Hand);
            return ManifestEffect.ManifestCard(game.Alice, card, game.Services.Zones);
        }

        var first = ManifestBear();
        var second = ManifestBear();
        CardNames.Of(first).Should().BeEmpty();
        CardNames.Of(second).Should().BeEmpty();
        StackTriggers(game);
        Firings(game, project).Should().HaveCount(2);

        if (turnUp) first.TurnFaceUp();
        else game.Leave(first, ZoneType.Graveyard);
        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(turnUp ? 1 : 2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatLostTheTypeDoesNotBlockTheDraw(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var namesake = (Permanent)game.Place(game.Alice, Bear);
        game.Services.Effects.Register(TypeEffects.NotACreature(namesake));
        namesake.IsEffectivelyCreature().Should().BeFalse();

        game.Enter(game.Alice, Bear);

        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ADoubleFacedCreatureCardInTheGraveyardOnlyHasItsFrontName(int seats, bool transformed)
    {
        const string gargoyle = "Thraben Gargoyle";
        using var game = Seats(seats);
        var project = PutProject(game);
        var model = (Permanent)game.Place(game.Bob, gargoyle);
        if (transformed) model.MdfcState!.Transform();
        var dead = (Permanent)game.Place(game.Alice, gargoyle, ZoneType.Graveyard);
        CardNames.Of(dead).Should().Equal(gargoyle);

        var clone = await EnterClone(game, model);
        CardNames.Of(clone).Should().Equal(transformed ? "Stonewing Antagonizer" : gargoyle);
        StackTriggers(game);
        Firings(game, project).Should().HaveCount(transformed ? 1 : 0);
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(transformed ? 1 : 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoSimultaneousEntrantsWithTheSameNameSeeOneAnother(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var first = game.Place(game.Alice, Bear, ZoneType.Hand);
        var second = game.Place(game.Alice, Bear, ZoneType.Hand);

        game.Services.Zones.MoveCardsTo([new ZoneMove(first, ZoneType.Battlefield, game.Alice),
            new ZoneMove(second, ZoneType.Battlefield, game.Alice)]);

        StackTriggers(game);
        Firings(game, project).Should().BeEmpty();
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(0);
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturnedEntrantHasANewIncarnation(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        var bear = (Permanent)game.Enter(game.Alice, Bear);
        StackTriggers(game);
        var old = Firings(game, project).Should().ContainSingle().Subject;

        game.Leave(bear, ZoneType.Exile);
        game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, game.Alice);

        StackTriggers(game);
        Firings(game, project).Should().HaveCount(2);
        old.TriggeringObject!.Object.Should().NotBe(bear.Ref);
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenEnchantmentsFiringKeepsItsControllerWhenControlChangesAgain(int seats)
    {
        using var game = Seats(seats);
        var project = PutProject(game);
        game.Place(game.Alice, Bear, ZoneType.Graveyard);
        game.Services.Effects.Register(ControlEffects.Gain(project, game.Bob));

        game.Enter(game.Bob, Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);
        game.Services.Effects.Register(ControlEffects.Gain(project, game.Alice));
        project.Controller.Should().BeSameAs(game.Alice);

        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(0);
        Drawn(game.Bob).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheEnchantmentUsesTheEntrantAndGraveyardOfItsOwnController(int seats)
    {
        using var game = Seats(seats);
        var original = PutProject(game);
        var copy = Copy(game, original, game.Bob);
        game.Place(game.Alice, Bear, ZoneType.Graveyard);

        game.Enter(game.Alice, Bear);
        game.Enter(game.Bob, Bear);
        StackTriggers(game);

        Firings(game, original).Should().BeEmpty();
        Firings(game, copy).Should().ContainSingle();
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(0);
        Drawn(game.Bob).Should().Be(1);
    }

    [Fact]
    public async Task AConcedingOwnersStolenEnchantmentLeavesItsFiringBehind()
    {
        using var game = Seats(4);
        var project = (Permanent)game.Place(game.Players[^1], Project);
        game.Services.Effects.Register(ControlEffects.Gain(project, game.Alice));
        game.Enter(game.Alice, Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();

        _ = game.Game.ConcedeWhenNextChecked(game.Players[^1]);
        game.CheckStateBasedActions();

        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(1);
    }

    private static Permanent PutProject(TestGame game) => (Permanent)game.Place(game.Alice, Project);

    private static int Drawn(Player player) => player.Zones.Hand.CardsView.Count;

    private static TriggeredAbility[] Firings(TestGame game, Permanent project) =>
        [.. game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(firing => ReferenceEquals(firing.Source, project))];

    private static void StackTriggers(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

    private static Permanent Copy(TestGame game, Permanent model, Player by) =>
        TokenFactory.CreateCopies(model, by, 1, game.Services.Zones).Single();

    private static Card EnterUnder(TestGame game, Player owner, Player controller, string name)
    {
        var card = game.Place(owner, name, ZoneType.Hand);
        game.Services.Zones.MoveCardsTo([new ZoneMove(card, ZoneType.Battlefield, controller)]);
        return card;
    }

    private static async Task<Permanent> EnterClone(TestGame game, Permanent model)
    {
        game.Script(game.Alice).QueueFromPile(model);
        game.Script(game.Alice).QueueYesNo(true);
        return (Permanent)await game.EnterAsync(game.Alice, "Clone");
    }
}
