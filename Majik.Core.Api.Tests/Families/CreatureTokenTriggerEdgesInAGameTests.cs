using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the one-event games of the <c>creature-tokens</c> row leave out: a replacement of the tokens' creation or
/// entry (CR 614.12, 614.16), and watchers that leave together with what they watch (CR 603.10a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "focused games of named cards; the per-card guards are TriggeredLineProofTests")]
[WholeCards.OwnCardRows("watchers that leave with what they watch, as a token copy or under another player's control")]
public sealed class CreatureTokenTriggerEdgesInAGameTests
{
    // CR 113.7a, 603.3a, 614.16: the ability is on the stack, so it needs its source no more, and "you" is still who cast.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubledTokensComeThoughTheSourceIsGone(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Young Pyromancer");
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        await CastBolt(game, game.Alice);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        AssertTokens(game, game.Alice, 2, "Elemental Token", CardSubtype.Elemental, 1, 1);
    }

    // CR 614.1c, 614.12, 614.16: the replacement looks at the token as it would enter; a doubled counter is on each of two.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ATokenEntersWithTheCounterAnotherPermanentGives(int seats, bool doubled)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Young Pyromancer");
        await ScenarioKit.PutReplacement(game, game.Alice, "Grumgully, the Generous");
        if (doubled) await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        await CastBolt(game, game.Alice);
        await game.ResolveAsync();

        var each = doubled ? 2 : 1;
        AssertTokens(game, game.Alice, each, "Elemental Token", CardSubtype.Elemental, 1 + each, 1 + each);
        Assert.All(Tokens(game.Alice), token => Assert.Equal(each, token.Counters.Count(CounterType.PlusOnePlusOne)));
    }

    // CR 614.1d: "creatures your opponents control enter tapped" is asked of the token's controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenEntersTappedWhereAnOpponentSaysSo(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Young Pyromancer");
        game.Place(game.Bob, "Young Pyromancer");
        await ScenarioKit.PutReplacement(game, game.Bob, "Authority of the Consuls");

        await CastBolt(game, game.Alice);
        await game.ResolveAsync();
        await CastBolt(game, game.Bob);
        await game.ResolveAsync();

        Assert.True(Assert.Single(Tokens(game.Alice)).IsTapped);
        Assert.False(Assert.Single(Tokens(game.Bob)).IsTapped);
    }

    // CR 603.10a: each watcher sees its own death and every other in the event, whoever controls the Cleric.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoReanimatorsDyingTogetherSeeEveryClericOfTheEvent(int seats)
    {
        using var game = Seats(seats);
        var hers = game.Place(game.Alice, "Rotlung Reanimator");
        var his = game.Place(game.Bob, "Rotlung Reanimator");
        var cleric = game.Place(game.Players[^1], "Bishop of Wings");
        var bears = game.Place(game.Alice, "Grizzly Bears");

        Die(game, hers, his, cleric, bears);
        await game.ResolveAsync();

        AssertTokens(game, game.Alice, 3, "Zombie Token", CardSubtype.Zombie, 2, 2);
        AssertTokens(game, game.Bob, 3, "Zombie Token", CardSubtype.Zombie, 2, 2);
    }

    // CR 603.10a: the Bishop watches Angels "you control", dying with it or not; it is no Angel itself.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABishopDyingWithAngelsSeesOnlyItsControllersAngels(int seats)
    {
        using var game = Seats(seats);
        var bishop = game.Place(game.Alice, "Bishop of Wings");
        var hers = game.Place(game.Alice, "Serra Angel");
        var his = game.Place(game.Bob, "Serra Angel");

        Die(game, bishop, hers, his);
        await game.ResolveAsync();

        AssertTokens(game, game.Alice, 1, "Spirit Token", CardSubtype.Spirit, 1, 1);
        Assert.Empty(Tokens(game.Bob));
    }

    // CR 111.1, 603.10a: "this creature or another nontoken Zombie": a token copy sees its own death, and no other watcher does.
    [Theory]
    [InlineData("Headless Rider", "Zombie Token", CardSubtype.Zombie, 2, 2)]
    [InlineData("Headless Rider", "Zombie Token", CardSubtype.Zombie, 4, 2)]
    [InlineData("Rat King, Pale Piper", "Rat Token", CardSubtype.Rat, 2, 1)]
    [InlineData("Rat King, Pale Piper", "Rat Token", CardSubtype.Rat, 4, 1)]
    public async Task OnlyTheTokenItselfSeesATokenWatcherDie(string name, string token, CardSubtype subtype, int seats, int size)
    {
        using var game = Seats(seats);
        var original = (Permanent)game.Place(game.Bob, name);
        Permanent copy;
        using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        // Another watcher of hers, which "nontoken" keeps from seeing the token die.
        game.Place(game.Alice, "Golgari Germination");

        Die(game, copy);
        await game.ResolveAsync();

        AssertTokens(game, game.Alice, 1, token, subtype, size, size);
        Assert.Empty(Tokens(game.Bob));
    }

    // CR 603.10a: an enchantment that leaves in the same event still sees the creatures die; "nontoken" leaves the token out.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEnchantmentLeavingWithTheCreaturesSeesTheNontokenOnes(int seats)
    {
        using var game = Seats(seats);
        var germination = game.Place(game.Alice, "Golgari Germination");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var angel = game.Place(game.Alice, "Serra Angel");
        var his = game.Place(game.Bob, "Grizzly Bears");
        Permanent token;
        using (game.Game.EnterScope()) token = TokenFactory.CreateCopies(bears, game.Alice, 1, game.Services.Zones).Single();

        Die(game, germination, bears, angel, his, token);
        await game.ResolveAsync();

        AssertTokens(game, game.Alice, 2, "Saproling Token", CardSubtype.Saproling, 1, 1);
        Assert.Empty(Tokens(game.Bob));
    }

    // CR 603.10a, 108.3: the last controller gets the token, not the owner whose graveyard the card is in.
    [Theory]
    [InlineData("Headless Rider", "Zombie Token", CardSubtype.Zombie, 2, 2)]
    [InlineData("Headless Rider", "Zombie Token", CardSubtype.Zombie, 4, 2)]
    [InlineData("Rotlung Reanimator", "Zombie Token", CardSubtype.Zombie, 2, 2)]
    [InlineData("Rotlung Reanimator", "Zombie Token", CardSubtype.Zombie, 4, 2)]
    [InlineData("Rat King, Pale Piper", "Rat Token", CardSubtype.Rat, 2, 1)]
    [InlineData("Rat King, Pale Piper", "Rat Token", CardSubtype.Rat, 4, 1)]
    public async Task AStolenWatchersOwnDeathGivesTheThiefTheToken(
        string name, string token, CardSubtype subtype, int seats, int size)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ChangeController(game.Bob);

        Die(game, source);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Contains(source, game.Alice.Zones.Graveyard.GetCards());
        AssertTokens(game, game.Bob, 1, token, subtype, size, size);
        Assert.Empty(Tokens(game.Alice));
    }

    // Its token line keeps the citation of the self-trigger row, so TriggeredLineProofTests, which takes the cards with a
    // product line, leaves the card out at four seats (CR 102.2, 102.3).
    [Fact]
    [ExpectsContainedFault]
    public Task AlliedTeamworkDoesWhatItSaysAtFourSeats() => WholeCards.WholeCards.PlayAtFourSeats("Allied Teamwork");

    // CR 604.1, 613.4c: the Ally the first line makes has the second line's bonus.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AlliedTeamworksTokenHasItsBonus(int seats)
    {
        using var game = Seats(seats);
        await ScenarioKit.PutReplacement(game, game.Alice, "Allied Teamwork");

        AssertTokens(game, game.Alice, 1, "Ally Token", CardSubtype.Ally, 2, 2);
    }

    private static TestGame Seats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static async Task CastBolt(TestGame game, Player caster)
    {
        game.SetTurn(caster);
        await ScenarioKit.Cast(game, caster, "Lightning Bolt", "R", game.Players.First(player => player != caster));
    }

    private static void Die(TestGame game, params Card[] together)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. together.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }

    private static List<Permanent> Tokens(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];

    private static void AssertTokens(TestGame game, Player creator, int count, string name, CardSubtype subtype, int power, int toughness)
    {
        var tokens = Tokens(creator);
        Assert.Equal(count, tokens.Count);
        Assert.All(tokens, token =>
        {
            Assert.Equal(name, token.Name);
            Assert.Equal(subtype, Assert.Single(token.GetEffectiveSubtypes()));
            Assert.Equal((power, toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Same(creator, token.Owner);
        });
        Assert.All(game.Players.Where(player => player != creator),
            player => Assert.DoesNotContain(Tokens(player), token => token.Name != name));
    }
}
