using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Destroy and exile spells read by the targeted removal family, against what they could get wrong.</summary>
public sealed class TargetedRemovalSpellAdversarialTests
{
    private static TestGame Seats(GameFormat format = GameFormat.Modern) =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library), format: format);

    private static Card InHand(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        return card;
    }

    private static async Task<IReadOnlyList<object>> Offered(TestGame game, Card spell)
    {
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = request => { offered = request.LegalCandidates; return [offered[0]]; };
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue($"{spell.Name} is cast");
        return offered;
    }

    // CR 701.13a, 702.12b: indestructible stops destruction, not exile.
    [Theory]
    [InlineData("Terminate", "BR", ZoneType.Battlefield)]
    [InlineData("Utter End", "2WB", ZoneType.Exile)]
    public async Task Indestructible_IsExiledButNotDestroyed(string name, string mana, ZoneType after)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var ooze = game.Place(game.Bob, "Predator Ooze");
        var spell = InHand(game, game.Alice, name, mana);
        (await game.CastAsync(game.Alice, spell, ooze)).Should().BeTrue();
        await game.ResolveAsync();

        ooze.Zone.Should().Be(after);
    }

    // CR 202.3, 202.3e: a token copy has the copied value and X is 0 on the battlefield.
    [Fact]
    public async Task ManaValue_IsReadFromThePermanentAsItIs()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var angel = (Permanent)game.Place(game.Bob, "Serra Angel");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var walker = game.Place(game.Bob, "Walking Ballista");
        var land = game.Place(game.Bob, "Forest");
        Permanent angelCopy, bearsCopy;
        using (game.Game.EnterScope())
        {
            angelCopy = TokenFactory.CreateCopies(angel, game.Bob, 1, game.Services.Zones).Single();
            bearsCopy = TokenFactory.CreateCopies(bears, game.Bob, 1, game.Services.Zones).Single();
        }
        ((Card)walker).Zone.Should().Be(ZoneType.Battlefield);

        var offered = await Offered(game, InHand(game, game.Alice, "Despark", "WB"));

        offered.Should().BeEquivalentTo(new object[] { angel, angelCopy });
        offered.Should().NotContain(new object[] { bears, bearsCopy, walker, land });
    }

    // CR 202.3b: the back face of a transforming card has the mana value of its front face.
    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352232609")]
    public async Task ATransformedPermanent_HasItsFrontFacesManaValue()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var delver = (Creature)game.Place(game.Bob, "Delver of Secrets");
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();

        var ofOne = await Offered(game, InHand(game, game.Alice, "Isolate", "W"));

        ofOne.Should().BeEquivalentTo(new object[] { delver });
    }

    // CR 205.1b: a land that became a creature is still a land; an artifact that became one is no land.
    [Fact]
    public async Task NonlandPermanent_LeavesAnimatedLandsAndArtifactLands()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var vault = (Permanent)game.Place(game.Alice, "Mutavault");
        var seat = game.Place(game.Bob, "Seat of the Synod");
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        await game.ResolveAsync();
        var animate = vault.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single(a => a is not Majik.Core.Abilities.IManaAbility);
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        await game.ResolveAsync();
        vault.IsEffectivelyCreature().Should().BeTrue();

        var offered = await Offered(game, InHand(game, game.Alice, "Utter End", "2WB"));

        offered.Should().BeEquivalentTo(new object[] { stone });
        offered.Should().NotContain(new object[] { vault, seat });
    }

    // CR 702.11, 702.16, 702.18: hexproof, shroud and protection stop the choice.
    [Fact]
    public async Task HexproofShroudAndProtection_StopTheChoice()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var theirs = game.Place(game.Bob, "Gladecover Scout");
        var shrouded = game.Place(game.Bob, "Silhana Ledgewalker");
        var protectedByColor = game.Place(game.Bob, "White Knight");
        var plain = game.Place(game.Carol, "Grizzly Bears");
        var mine = game.Place(game.Alice, "Gladecover Scout");

        var offered = await Offered(game, InHand(game, game.Alice, "Doom Blade", "1B"));

        offered.Should().BeEquivalentTo(new object[] { plain, mine });
        offered.Should().NotContain(new object[] { theirs, shrouded, protectedByColor });
    }

    // CR 208.3, 608.2b, 613.4: toughness is read as the spell resolves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ToughnessIsReadAgainAsItResolves(bool raised)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var anthem = game.Place(game.Bob, "Glorious Anthem");
        var spell = InHand(game, game.Alice, "Pillar of Light", "2W");
        (await game.CastAsync(game.Alice, spell, giant)).Should().BeTrue("the Anthem makes it 4/4");
        if (!raised) ScenarioKit.Leave(game, anthem);
        await game.ResolveAsync();

        giant.Zone.Should().Be(raised ? ZoneType.Exile : ZoneType.Battlefield);
    }

    // CR 614.6, 903.9a: a commander that would be destroyed may go to its command zone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADestroyedCommander_MayGoToTheCommandZone(bool moves)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]),
            new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        var commander = (Card)game.Bob.Zones.Command.GetCards().Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Bob);
        game.Script(game.Bob).QueueYesNo(moves);
        var spell = InHand(game, game.Alice, "Terminate", "BR");
        (await game.CastAsync(game.Alice, spell, commander)).Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(moves ? ZoneType.Command : ZoneType.Graveyard);
    }

    // CR 800.4a: the target's controller or the caster concedes with the spell on the stack; the game goes on.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcessionWithTheSpellOnTheStack(bool caster)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, game.Alice, "Terminate", "BR");
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();

        var leaving = caster ? game.Alice : game.Bob;
        var concession = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(leaving);
        if (caster) target.Zone.Should().Be(ZoneType.Battlefield, "the caster's spell left with them");
    }
}
