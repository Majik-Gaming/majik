using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Tap and untap of targets and "untap up to N lands": what the line families' own games do not reach (CR 207.2d,
/// 601.2c, 608.2b, 608.2d, 701.26).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TapUntapInAGameTests
{
    private const string Pike = "Fleet Captain Christopher Pike";

    private static TestGame Table(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(new TestSeat(), new TestSeat(), new TestSeat(), dave: new TestSeat());

    private static Permanent Put(TestGame game, Player owner, string name)
    {
        var card = (Permanent)game.Place(owner, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static ActivatedAbility Ability(Permanent source, int index) =>
        source.Abilities.OfType<ActivatedAbility>().ElementAt(index);

    // One answer holds every pick of the one slot.
    private static async Task<bool> Activate(TestGame game, ActivatedAbility ability, params Permanent[] targets)
    {
        game.Script(game.Alice).QueueTargets([.. targets]);
        return await game.ActivateAsync(game.Alice, ability);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Pike_UntapsTwoOthersAndTapsTwoOthers(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var pike = Put(game, game.Alice, Pike);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        bears.Tap();
        giant.Tap();

        game.AddMana(game.Alice, "C");
        (await Activate(game, Ability(pike, 0), bears, giant)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().NotContain(pike);
        await game.ResolveAsync();
        (bears.IsTapped, giant.IsTapped, pike.IsTapped).Should().Be((false, false, true));

        pike.Untap();
        game.AddMana(game.Alice, "CC");
        game.Script(game.Alice).DiscardQueuedAnswers();
        (await Activate(game, Ability(pike, 1), bears, giant)).Should().BeTrue();
        await game.ResolveAsync();
        (bears.IsTapped, giant.IsTapped).Should().Be((true, true));
    }

    // CR 601.2c: exactly two targets.
    [Fact]
    public async Task Pike_WithOneOtherCreature_CannotBeActivated()
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var pike = Put(game, game.Alice, Pike);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "C");

        (await Activate(game, Ability(pike, 0), bears)).Should().BeFalse();
        pike.IsTapped.Should().BeFalse();
    }

    // CR 701.26a, 603.2: a permanent that does not change gives no event. CR 608.2b: the other target still changes.
    [Fact]
    public async Task OnlyAChangeIsAnEvent_AndAGoneTargetStopsNothingElse()
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var pike = Put(game, game.Alice, Pike);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        bears.Tap();
        var tapped = game.Record<PermanentTappedEvent>();
        game.AddMana(game.Alice, "CC");

        (await Activate(game, Ability(pike, 1), bears, giant)).Should().BeTrue();
        await game.ResolveAsync();
        tapped.Select(e => e.Permanent).Should().Equal(pike, giant);

        pike.Untap();
        game.AddMana(game.Alice, "C");
        (await Activate(game, Ability(pike, 0), bears, giant)).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Graveyard, game.Bob);
        await game.ResolveAsync();
        giant.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FranticSearch_UntapsAnyLandsChosenAsItResolves(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var mine = Put(game, game.Alice, "Island");
        var theirs = Put(game, game.Bob, "Forest");
        var left = Put(game, game.Alice, "Plains");
        mine.Tap();
        theirs.Tap();
        left.Tap();
        var search = (Card)game.Place(game.Alice, "Frantic Search", ZoneType.Hand);
        game.AddMana(game.Alice, "CCU");
        // Up to three: two, one of them another player's, then none.
        game.Script(game.Alice).QueueFromBattlefield(mine);
        game.Script(game.Alice).QueueFromBattlefield(theirs);
        game.Script(game.Alice).QueueFromBattlefield((ICard?)null);

        (await game.CastAsync(game.Alice, search)).Should().BeTrue();
        await game.ResolveAsync();

        (mine.IsTapped, theirs.IsTapped, left.IsTapped).Should().Be((false, false, true));
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }
}
