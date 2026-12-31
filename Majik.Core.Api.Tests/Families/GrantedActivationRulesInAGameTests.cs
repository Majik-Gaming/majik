using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>An activated ability that another card gives, at a table of four: who may use it, who gets what it does, and
/// what is left when the giver or the bearer changes (CR 113.7a, 113.8, 602.2, 613.1f).</summary>
public sealed class GrantedActivationRulesInAGameTests
{
    private static readonly StaticGrantFamily Family = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenGoesToThePlayerWhoActivated(bool stolenInAnswer)
    {
        using var game = Table();
        var bearer = Ready(game, game.Bob, "Hill Giant");
        Attach(game, game.Carol!, "Presence of Gond", bearer);
        if (!stolenInAnswer) Steal(game, bearer, game.Alice);
        var activator = stolenInAnswer ? game.Bob : game.Alice;

        Assert.False(await game.ActivateAsync(game.Carol!, Given(bearer).Single()));
        Assert.True(await game.ActivateAsync(activator, Given(bearer).Single()));
        if (stolenInAnswer) Steal(game, bearer, game.Alice);
        await game.ResolveAsync();

        Assert.All(game.Players, player => Assert.Equal(player == activator ? 1 : 0,
            player.Zones.Battlefield.CardsView.Count(card => card.Name.Contains("Elf Warrior", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task AStolenGiverServesItsNewControllersCreatures()
    {
        using var game = Table();
        var giver = Ready(game, game.Bob, "Resplendent Mentor");
        var theirs = Ready(game, game.Bob, "Savannah Lions");
        var mine = Ready(game, game.Alice, "Savannah Lions");
        Assert.Single(Given(theirs));
        Assert.Empty(Given(mine));

        Steal(game, giver, game.Alice);

        Assert.Empty(Given(theirs));
        Assert.True(await game.ActivateAsync(game.Alice, Given(mine).Single()));
        await game.ResolveAsync();
        Assert.Equal((21, 20), (game.Alice.LifeTotal, game.Bob.LifeTotal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGiverWithNoAbilitiesGivesNoneAndABearerKeepsOnlyALaterGift(bool giverLosesThem)
    {
        using var game = Table();
        var giver = Ready(game, game.Bob, "Clot Sliver");
        var bearer = Ready(game, game.Bob, "Metallic Sliver");
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Alice, "Merfolk Trickster");
        game.Script(game.Alice).OtherTargets = _ => [giverLosesThem ? giver : bearer];
        await game.ResolveAsync();

        Assert.Empty(Given(bearer));
        Assert.Equal(giverLosesThem ? 0 : 1, Given(giver).Length);
        Ready(game, game.Bob, "Clot Sliver");
        Assert.Single(Given(bearer));
    }

    [Fact]
    public async Task APhasedOutGiverGivesNothingUntilItIsBack()
    {
        using var game = Table();
        var giver = Ready(game, game.Bob, "Clot Sliver");
        var bearer = Ready(game, game.Bob, "Metallic Sliver");
        var ripple = game.Place(game.Alice, "Reality Ripple", ZoneType.Hand);
        game.AddMana(game.Alice, "{U}{U}");
        Assert.True(await game.CastAsync(game.Alice, ripple, giver));
        await game.ResolveAsync();
        Assert.Empty(Given(bearer));

        await game.RunTurnAsync(game.Bob);

        Assert.Single(Given(bearer));
    }

    [Fact]
    public async Task AnEquipmentMovedInAnswerLeavesTheDamageWithItsFirstBearer()
    {
        using var game = Table();
        var bow = Ready(game, game.Bob, "Viridian Longbow");
        var first = Ready(game, game.Bob, "Hill Giant");
        var next = Ready(game, game.Bob, "Craw Wurm");
        bow.AttachTo(first);
        game.CheckStateBasedActions();
        var damage = game.Record<DamageDealtEvent>();

        Assert.True(await game.ActivateAsync(game.Bob, Given(first).Single(), game.Alice));
        bow.AttachTo(next);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Empty(Given(first));
        Assert.Single(Given(next));
        Assert.Same(first, Assert.Single(damage).SourceCard);
        Assert.True(first.IsTapped);
        Assert.False(next.IsTapped);
    }

    // CR 113.7a, 608.2h: the power it last had when it is gone, the power it has when only the boost is.
    [Theory]
    [InlineData(true, 15)]
    [InlineData(false, 17)]
    public async Task DamageEqualToPowerReadsTheBearerAsItResolves(bool bearerDies, int life)
    {
        using var game = Table();
        var bearer = Ready(game, game.Bob, "Hill Giant");
        Attach(game, game.Bob, "Burning Anger", bearer);
        var boost = Attach(game, game.Bob, "Savage Silhouette", bearer);
        var anger = Given(bearer).Single(ability => ability.Label!.Contains("equal to its power", StringComparison.Ordinal));

        Assert.True(await game.ActivateAsync(game.Bob, anger, game.Alice));
        game.Leave(bearerDies ? bearer : boost, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.Equal(life, game.Alice.LifeTotal);
    }

    [Fact]
    public void ACopyOfTheBearerHasNoGiftAndACopyOfTheGiverGives()
    {
        using var game = Table();
        var bearer = Ready(game, game.Bob, "Hill Giant");
        Attach(game, game.Bob, "Power of Fire", bearer);
        var twin = TokenFactory.CreateCopies(bearer, game.Bob, 1, game.Services.Zones).Single();
        var giver = Ready(game, game.Alice, "Resplendent Mentor");
        var white = Ready(game, game.Bob, "Savannah Lions");
        game.CheckStateBasedActions();
        Assert.Empty(Given(twin));
        Assert.Empty(Given(white));

        var copy = TokenFactory.CreateCopies(giver, game.Bob, 1, game.Services.Zones).Single();
        game.CheckStateBasedActions();
        Assert.Single(Given(white));
        game.Leave(copy, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        Assert.Empty(Given(white));
    }

    // "Slivers" and "Zombies" are permanents of the type, "Sliver creatures" are not (CR 109.2, 205.3).
    [Fact]
    public void AKindredArtifactIsASliverButNoSliverCreature()
    {
        using var game = Table();
        var artifact = CardDefinition.Artifact("Fixture Kindred", "{1}").WithType(CardType.Kindred)
            .WithSubtype(CardSubtype.Sliver).WithSubtype(CardSubtype.Zombie).Build();
        var bearer = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(artifact, game.Bob));
        var master = Ready(game, game.Alice, "Zombie Master");
        Assert.Single(Given(bearer));
        Assert.Empty(Given(master));

        Ready(game, game.Alice, "Clot Sliver");
        Assert.Equal(2, Given(bearer).Length);
        Ready(game, game.Alice, "Spectral Sliver");
        Assert.Equal(2, Given(bearer).Length);
    }

    [Fact]
    public async Task AnAttackerIsShotOnlyWhileItFights()
    {
        using var game = Table();
        Ready(game, game.Alice, "Quilled Sliver");
        var bearer = Ready(game, game.Bob, "Metallic Sliver");
        var attacker = Ready(game, game.Carol!, "Raging Goblin");
        game.SetTurn(game.Carol!, StepStateType.DeclareAttackers);
        Assert.False(await game.ActivateAsync(game.Bob, Given(bearer).Single()));
        LiveAttack.Declare(game.Carol!, game.Bob, attacker);

        Assert.True(await game.ActivateAsync(game.Bob, Given(bearer).Single(), attacker));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    [Theory]
    [InlineData("All Slivers have \"{1}: You gain 1 life. Activate only once each turn.\"")]
    [InlineData("All Slivers have \"{T}: Add {G}.\"")]
    [InlineData("All Slivers have \"{T}: Add {G}. You gain 1 life.\"")]
    [InlineData("All Slivers have \"{T}: You gain 1 life. Add {G}.\"")]
    [InlineData("All Slivers have \"{T}: You gain 1 life.\" and \"{T}: Draw a card.\"")]
    [InlineData("All Slivers have \"{T}: You gain 1 life\"")]
    [InlineData("All Slivers have \"{1}, Exile this card from your graveyard: You gain 1 life.\"")]
    [InlineData("Creatures with flying have \"{T}: You gain 1 life.\"")]
    [InlineData("Creatures with power 4 or greater have \"{T}: You gain 1 life.\"")]
    [InlineData("As long as you control a Swamp, all Slivers have \"{T}: You gain 1 life.\"")]
    public void WordsNoGameHasProvedAreNotRead(string line) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture Giver", TypeLine = "Enchantment", OracleText = line }, line));

    private static TestGame Table()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 9)]);
        return new TestGame(Seat(), Seat(), Seat(), dave: Seat());
    }

    private static ActivatedAbility[] Given(Permanent bearer) =>
        [.. bearer.Abilities.OfType<ActivatedAbility>().Where(ability => ability.Label is not null)];

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        game.CheckStateBasedActions();
        return permanent;
    }

    private static Permanent Attach(TestGame game, Player player, string name, Permanent bearer)
    {
        var aura = (Permanent)game.Place(player, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, player, auraEntry: AuraEntry.AttachedTo(bearer));
        game.CheckStateBasedActions();
        return aura;
    }

    private static void Steal(TestGame game, Permanent permanent, Player thief)
    {
        permanent.ChangeController(thief);
        permanent.ClearSummoningSickness();
        game.CheckStateBasedActions();
    }
}
