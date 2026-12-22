using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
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
    [Fact]
    public async Task ATransformedPermanent_HasItsFrontFacesManaValue()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var delver = (Creature)game.Place(game.Bob, "Delver of Secrets // Insectile Aberration");
        using (game.Game.EnterScope()) delver.MdfcState!.Transform();
        delver.Name.Should().Be("Insectile Aberration");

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

    // CR 702.21a: ward is no bar to the choice; it counters the spell unless its caster pays.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ward_TaxesTheSpell(bool pays)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var raptor = game.Place(game.Bob, "Hulking Raptor");
        var spell = InHand(game, game.Alice, "Terminate", "BR");
        game.AddMana(game.Alice, "GG");
        game.Script(game.Alice).QueueYesNo(pays);
        (await game.CastAsync(game.Alice, spell, raptor)).Should().BeTrue();
        await game.ResolveAsync();

        raptor.Zone.Should().Be(pays ? ZoneType.Graveyard : ZoneType.Battlefield);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 105.2, 608.2b: how many colours the target has is read again as the spell resolves.
    [Theory]
    [InlineData(new[] { ManaColor.Red }, ZoneType.Exile)]
    [InlineData(new[] { ManaColor.Red, ManaColor.Blue }, ZoneType.Battlefield)]
    [InlineData(new ManaColor[0], ZoneType.Battlefield)]
    public async Task Monocolored_IsReadAgainAsItResolves(ManaColor[] becomes, ZoneType after)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, game.Alice, "Vanishing Verse", "WB");
        (await game.CastAsync(game.Alice, spell, bears)).Should().BeTrue();
        game.Services.Effects.Register(ColorEffects.BecomesColors(bears, becomes));
        await game.ResolveAsync();

        bears.Zone.Should().Be(after);
    }

    // CR 102.3, 109.5: a teammate's creature is one you don't control, and no opponent's.
    [Theory]
    [InlineData("target creature you don't control", true)]
    [InlineData("target creature an opponent controls", false)]
    public async Task ATeammatesCreature_IsYouDontControl_AndNotAnOpponents(string words, bool teammate)
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2));
        game.SetTurn(game.Alice);
        var creatures = game.Players.Select(p => game.Place(p, "Grizzly Bears")).ToList();

        var offered = await Offered(game, Fixture(game, $"destroy;{words}"));

        offered.Should().BeEquivalentTo(creatures.Skip(teammate ? 1 : 2));
    }

    // CR 608.2b: control is read again as the spell resolves.
    [Fact]
    public async Task ATargetTheCasterTookInResponse_IsNoLongerOneTheyDontControl()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        (await game.CastAsync(game.Alice, Fixture(game, "destroy;target creature you don't control"), bears)).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(bears, game.Alice));
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.10a, 608.2b, 701.8a: two targets leave together, so each sees the other die; one that became illegal stays.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoTargets_LeaveTogether_AndAnIllegalOneStays(bool blinked)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var artist = game.Place(game.Bob, "Blood Artist");
        var other = game.Place(game.Carol, "Blood Artist");
        foreach (var player in new[] { game.Bob, game.Carol })
            for (var i = 0; i < 2; i++) game.Script(player).QueueTargets([game.Alice]);
        game.Script(game.Alice).QueueTargets([artist, other]);
        (await game.CastAsync(game.Alice, Fixture(game, "destroy;up to two target creatures"))).Should().BeTrue();
        if (blinked)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(other, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(other, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        }
        await game.ResolveAsync();
        await game.ResolveAsync();

        artist.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(blinked ? ZoneType.Battlefield : ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(blinked ? 18 : 16, "each Blood Artist sees every creature that died");
    }

    // CR 115.6: "up to two" with none chosen is cast and does nothing.
    [Fact]
    public async Task UpToTwo_WithNoneChosen_DoesNothing()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var spell = Fixture(game, "exile;up to two target creatures");
        game.Script(game.Alice).OtherTargets = _ => [];
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        (bears.Zone, spell.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Graveyard));
    }

    // CR 701.19c: the shield of a permanent that can't be regenerated is not used up when indestructible keeps it.
    [Fact]
    public async Task AShieldIsNotUsedUp_ByADestructionThatCantBeRegenerated()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var ooze = (Permanent)game.Place(game.Bob, "Predator Ooze");
        ooze.AddRegenerationShield();
        (await game.CastAsync(game.Alice, InHand(game, game.Alice, "Terminate", "BR"), ooze)).Should().BeTrue();
        await game.ResolveAsync();

        (ooze.Zone, ooze.RegenerationShieldCount).Should().Be((ZoneType.Battlefield, 1));
    }

    // A spell of the family for words no card of this slice prints.
    private static Card Fixture(TestGame game, string reading)
    {
        var spell = new TargetedRemovalSpellFamily().DefineSpell(new LineReading(TargetedRemovalSpellFamily.FamilyName, reading));
        spell.Should().NotBeNull($"\"{reading}\" is a reading");
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Instant("Removal Fixture", "{0}")
            .Spell(targets => targets.Target(spell!.Targets[0]), spell!.Effect).Build(), game.Alice), ZoneType.Hand);
    }

    // CR 614.6, 903.9a: a commander that was destroyed or exiled may go to its command zone.
    [Theory]
    [InlineData("Terminate", "BR", ZoneType.Graveyard, true)]
    [InlineData("Terminate", "BR", ZoneType.Graveyard, false)]
    [InlineData("Utter End", "2WB", ZoneType.Exile, true)]
    [InlineData("Utter End", "2WB", ZoneType.Exile, false)]
    public async Task ARemovedCommander_MayGoToTheCommandZone(string name, string mana, ZoneType to, bool moves)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]),
            new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        var commander = (Card)game.Bob.Zones.Command.GetCards().Single();
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Bob);
        game.Script(game.Bob).QueueYesNo(moves);
        var spell = InHand(game, game.Alice, name, mana);
        (await game.CastAsync(game.Alice, spell, commander)).Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(moves ? ZoneType.Command : to);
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
