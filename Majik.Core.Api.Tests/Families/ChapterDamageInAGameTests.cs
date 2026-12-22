using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ChapterSagaGame;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"This Saga deals N damage to each creature and each opponent" as a chapter, in real games.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ChapterDamageInAGameTests
{
    private const string Red = "{1}{R}";

    internal const string Fire = "I — This Saga deals 2 damage to each creature and each opponent.";

    private static List<DamageDealtEvent> Damage(TestGame game) => game.Record<DamageDealtEvent>();

    private static async Task<Permanent> EnterFire(TestGame game, Player player, string text = Fire)
    {
        var saga = Build(text, player, Red);
        await game.EnterAsync(player, saga);
        return saga;
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    // CR 120.3, 608.2: every creature, the controller's too, and each opponent, in one event; never the controller.
    [Fact]
    public async Task FourSeats_EveryCreatureAndEveryOpponentIsDealtTheDamageAtOnce()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var mine = Put(game, game.Alice, "Hill Giant");
        var theirs = Put(game, game.Bob, "Grizzly Bears");
        var damage = Damage(game);
        var life = game.Players.ToDictionary(p => p, p => p.LifeTotal);

        await EnterFire(game, game.Alice);
        await game.ResolveAsync();

        damage.Select(d => d.TargetPlayer).OfType<Player>().Should()
            .BeEquivalentTo([game.Bob, game.Carol, game.Players[3]]);
        damage.Select(d => d.TargetCard).OfType<ICard>().Should().BeEquivalentTo([mine, theirs]);
        damage.Should().OnlyContain(d => d.Amount == 2);
        game.Alice.LifeTotal.Should().Be(life[game.Alice]);
        game.Bob.LifeTotal.Should().Be(life[game.Bob] - 2);
        mine.Zone.Should().Be(ZoneType.Battlefield, "2 damage does not kill a 3/3");
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.16e, 702.12b: protection from red prevents it, an indestructible creature stays, a planeswalker is no creature.
    [Fact]
    public async Task ProtectionIndestructibleAndPlaneswalkers()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var paladin = Put(game, game.Bob, "Paladin en-Vec");
        var myr = Put(game, game.Bob, "Darksteel Myr");
        var jace = Put(game, game.Bob, "Jace Beleren");
        var damage = Damage(game);

        await EnterFire(game, game.Alice);
        await game.ResolveAsync();

        paladin.Zone.Should().Be(ZoneType.Battlefield);
        myr.Zone.Should().Be(ZoneType.Battlefield);
        damage.Select(d => d.TargetCard).Should().NotContain([paladin, jace]);
        damage.Select(d => d.TargetCard).Should().Contain(myr);
    }

    // CR 113.7a, 608.2h: the Saga leaves in response; the source is as it last existed, so protection from red still applies.
    [Fact]
    public async Task TheSagaDestroyedInResponseStillDealsItsDamageAsARedSource()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var paladin = Put(game, game.Bob, "Paladin en-Vec");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var saga = await EnterFire(game, game.Alice);
        var life = game.Bob.LifeTotal;

        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", saga);
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(life - 2);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        paladin.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 616.1: a doubler applies to each recipient.
    [Fact]
    public async Task ADamageDoublerAppliesToEachRecipient()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Furnace of Rath");
        var giant = Put(game, game.Bob, "Hill Giant");
        var (bob, carol) = (game.Bob.LifeTotal, game.Carol.LifeTotal);

        await EnterFire(game, game.Alice);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(bob - 4);
        game.Carol.LifeTotal.Should().Be(carol - 4);
        giant.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 615.1, 616.1: a prevention applies to the recipient it names and no other.
    [Fact]
    public async Task APreventionAppliesToItsOwnRecipientOnly()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Services.Replacements.Register<DamageIntent>(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, game.Bob) && intent.Amount > 0,
            (intent, _) => intent with { Amount = intent.Amount - 1 }, oneShot: true));
        var (bob, carol) = (game.Bob.LifeTotal, game.Carol.LifeTotal);

        await EnterFire(game, game.Alice);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(bob - 1);
        game.Carol.LifeTotal.Should().Be(carol - 2);
    }

    // CR 704.3, 704.5a: two opponents at 2 life both lose in the same check.
    [Fact]
    public async Task TwoOpponentsDieTogether()
    {
        using var game = new TestGame(bob: new(Life: 2), carol: new(Life: 2), dave: new());
        game.SetTurn(game.Alice);

        await EnterFire(game, game.Alice);
        await game.ResolveAsync();

        game.Bob.HasLost.Should().BeTrue();
        game.Carol.HasLost.Should().BeTrue();
        game.Players[^1].HasLost.Should().BeFalse();
    }
}
