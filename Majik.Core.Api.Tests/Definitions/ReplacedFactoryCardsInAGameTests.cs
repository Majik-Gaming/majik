using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// Cards whose hand-written factory <c>replace-factories</c> replaced, in real games: what their old factory tests
/// showed about the engine, and that "you" is the player who controls the ability even when the card is another
/// player's and has left (CR 109.5, 602.2a, 113.7a).
/// </summary>
public sealed class ReplacedFactoryCardsInAGameTests
{
    private const string Pool = "{W}{W}{B}{B}{G}{G}{R}{R}{U}{U}";

    // A game in which Bob has taken Alice's permanent and may act with it.
    private static (TestGame Game, Card Source) Stolen(string card)
    {
        var game = new TestGame();
        var source = game.Place(game.Alice, card);
        var permanent = (Permanent)source;
        permanent.ChangeController(game.Bob);
        permanent.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, Pool);
        return (game, source);
    }

    private static ActivatedAbility Ability(Card card) =>
        card.Abilities.OfType<ActivatedAbility>().First(a => !a.Costs.Any(c => c.Description.Contains("Discard", StringComparison.OrdinalIgnoreCase)));

    private static async Task ActivateAndResolve(TestGame game, Player player, Card source, params object[] targets)
    {
        (await game.ActivateAsync(player, Ability(source), targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // The source leaves while its ability is on the stack (CR 113.7a, 608.2h).
    private static async Task ActivateThenLoseTheSource(TestGame game, Player player, Card source)
    {
        (await game.ActivateAsync(player, Ability(source))).Should().BeTrue();
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static int Counters(Card card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private static IReadOnlyCollection<string> Keywords(TestGame game, Card card) =>
        game.Services.Effects.Compute((Permanent)card).Keywords;

    [Theory]
    [InlineData("Bountiful Landscape", "Island")]
    [InlineData("Twisted Landscape", "Swamp")]
    public async Task AStolenLandscape_PutsItsControllersBasicOntoTheBattlefieldTapped(string card, string basic)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, basic, ZoneType.Library);
        var theirs = game.Place(game.Bob, basic, ZoneType.Library);

        await ActivateAndResolve(game, game.Bob, source);

        theirs.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)theirs).Controller.Should().BeSameAs(game.Bob);
        ((Permanent)theirs).IsTapped.Should().BeTrue();
        mine.Zone.Should().Be(ZoneType.Library);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Renegade Map")]
    [InlineData("Traveler's Amulet")]
    [InlineData("Journeyer's Kite")]
    public async Task AStolenMap_SearchesItsControllersLibrary_AndRevealsTheCard(string card)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, "Forest", ZoneType.Library);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Library);
        var revealed = game.Record<CardRevealedEvent>();

        await ActivateAndResolve(game, game.Bob, source);

        theirs.Zone.Should().Be(ZoneType.Hand);
        mine.Zone.Should().Be(ZoneType.Library);
        revealed.Should().ContainSingle("the card is revealed (CR 701.20a)");
    }

    [Theory]
    [InlineData("Renegade Map")]
    [InlineData("Traveler's Amulet")]
    public async Task AMap_WithNoBasicLand_IsStillSacrificed_AndMovesNothing(string card)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, card);
        var nonbasic = game.Place(game.Alice, "Stomping Ground", ZoneType.Library);
        game.AddMana(game.Alice, Pool);

        await ActivateAndResolve(game, game.Alice, source);

        nonbasic.Zone.Should().Be(ZoneType.Library);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TwistedLandscape_FetchesNeitherAnotherBasicNorANonbasic()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Twisted Landscape");
        var plains = game.Place(game.Alice, "Plains", ZoneType.Library);
        var dual = game.Place(game.Alice, "Stomping Ground", ZoneType.Library);

        await ActivateAndResolve(game, game.Alice, source);

        plains.Zone.Should().Be(ZoneType.Library);
        dual.Zone.Should().Be(ZoneType.Library);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TwistedLandscape_Cycled_DrawsAndSaysSo()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Twisted Landscape", ZoneType.Hand);
        var top = game.Place(game.Alice, "Lightning Bolt", ZoneType.Library);
        game.AddMana(game.Alice, "{B}{R}{G}");
        var cycled = game.Record<CardCycledEvent>();

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.Any(c => c.Description.Contains("Discard", StringComparison.OrdinalIgnoreCase))))).Should().BeTrue();
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Hand);
        cycled.Should().ContainSingle().Which.Card.Should().BeSameAs(source);
    }

    [Fact]
    public async Task AStolenTinkersTote_GivesItsControllerTheLife()
    {
        var (game, source) = Stolen("Tinker's Tote");
        using var disposing = game;

        await ActivateAndResolve(game, game.Bob, source);

        game.Bob.LifeTotal.Should().Be(23);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AStolenSelflessSpirit_MakesItsControllersCreaturesIndestructible()
    {
        var (game, source) = Stolen("Selfless Spirit");
        using var disposing = game;
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");

        await ActivateAndResolve(game, game.Bob, source);

        Keywords(game, theirs).Should().Contain("Indestructible");
        Keywords(game, mine).Should().NotContain("Indestructible");
    }

    [Fact]
    public async Task AStolenCaveOfTemptation_PutsTwoCountersOnAnyCreature_OnlyAsASorcery()
    {
        var (game, source) = Stolen("Cave of Temptation");
        using var disposing = game;
        var first = game.Place(game.Alice, "Grizzly Bears");
        var mine = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        (await game.ActivateAsync(game.Bob, Ability(source), mine)).Should().BeFalse("it is activated only as a sorcery (CR 307.5)");
        Counters(mine).Should().Be(0);

        game.SetTurn(game.Bob);
        await ActivateAndResolve(game, game.Bob, source, mine);

        Counters(mine).Should().Be(2);
        Counters(first).Should().Be(0, "only the chosen target gets counters");
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Gavony Township", "Grizzly Bears")]
    [InlineData("Steel Overseer", "Ornithopter")]
    public async Task AStolenSourceThatHasLeft_PutsCountersOnItsActivatorsCreatures(string card, string creature)
    {
        var (game, source) = Stolen(card);
        using var disposing = game;
        var mine = game.Place(game.Alice, creature);
        var theirs = game.Place(game.Bob, creature);

        await ActivateThenLoseTheSource(game, game.Bob, source);

        Counters(theirs).Should().Be(1);
        Counters(mine).Should().Be(0);
    }

    [Theory]
    [InlineData("Gavony Township", "Grizzly Bears")]
    [InlineData("Steel Overseer", "Ornithopter")]
    public async Task HardenedScales_AddsACounterToEachCreature(string card, string creature)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, card);
        (source as Permanent)!.ClearSummoningSickness();
        game.Place(game.Alice, "Hardened Scales");
        var first = game.Place(game.Alice, creature);
        var second = game.Place(game.Alice, creature);
        var other = game.Place(game.Bob, creature);
        game.AddMana(game.Alice, Pool);

        await ActivateAndResolve(game, game.Alice, source);

        Counters(first).Should().Be(2);
        Counters(second).Should().Be(2);
        Counters(other).Should().Be(0);
    }

    [Fact]
    public async Task SteelOverseer_PumpsItself_AndNoCreatureThatIsNoArtifact()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Steel Overseer");
        ((Permanent)source).ClearSummoningSickness();
        var bears = game.Place(game.Alice, "Grizzly Bears");

        await ActivateAndResolve(game, game.Alice, source);

        Counters(source).Should().Be(1);
        Counters(bears).Should().Be(0);
    }

    [Fact]
    public async Task AStolenVaultThatHasLeft_GivesItsActivatorsCreaturesDeathtouchAndLifelink()
    {
        var (game, source) = Stolen("Vault of the Archangel");
        using var disposing = game;
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");

        await ActivateThenLoseTheSource(game, game.Bob, source);

        Keywords(game, theirs).Should().Contain(["Deathtouch", "Lifelink"]);
        Keywords(game, mine).Should().NotContain("Deathtouch").And.NotContain("Lifelink");
    }

    /// <summary>Another permanent that has Steel Overseer's ability (as Agatha's Soul Cauldron gives it) taps itself
    /// and counts its own controller's creatures (CR 109.5, 113.7).</summary>
    [Fact]
    public async Task SteelOverseersAbility_OnAnotherPermanent_IsThatPermanentsOwn()
    {
        using var game = new TestGame();
        var printed = Ability(game.Place(game.Alice, "Steel Overseer", ZoneType.Exile));
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bearer.ClearSummoningSickness();
        var mine = game.Place(game.Alice, "Ornithopter");
        var theirs = game.Place(game.Bob, "Ornithopter");
        printed.RebindSafe.Should().BeTrue();
        var given = printed.RebindTo(bearer, game.Bob);
        bearer.AddAbility(given);
        game.SetTurn(game.Bob);

        (await game.ActivateAsync(game.Bob, given)).Should().BeTrue();
        await game.ResolveAsync();

        bearer.IsTapped.Should().BeTrue();
        Counters(theirs).Should().Be(1);
        Counters(mine).Should().Be(0);
    }

    private static TestGame Seats(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static async Task<Card> CastAndResolve(TestGame game, string card, params object[] targets)
    {
        var cast = game.Place(game.Alice, card, ZoneType.Hand);
        game.AddMana(game.Alice, Pool);
        (await game.CastAsync(game.Alice, cast, targets)).Should().BeTrue();
        await game.ResolveAsync();
        return cast;
    }

    private static async Task TapFor(TestGame game, Card source, ManaColor color)
    {
        var permanent = (Permanent)source;
        if (permanent.IsTapped) permanent.Untap();
        permanent.ClearSummoningSickness();
        var before = Of();
        var mana = source.Abilities.OfType<IManaAbility>().First(a => color switch
        {
            ManaColor.Green => a.ManaGenerated.Green == 1, ManaColor.Red => a.ManaGenerated.Red == 1,
            ManaColor.Blue => a.ManaGenerated.Blue == 1, _ => a.ManaGenerated.Colorless == 1,
        });
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, mana))).Should().BeTrue();
        permanent.IsTapped.Should().BeTrue();
        Of().Should().Be(before + 1);

        int Of() => game.Alice.ManaPool.Units.Count(unit => unit.Color == color);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLands_DoWhatTheyPrint(int seats)
    {
        using var game = Seats(seats);
        var last = game.Players[^1];
        var mine = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Creature)game.Place(last, "Grizzly Bears");

        var inn = game.Enter(game.Alice, "Adventurer's Inn");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
        game.Players.Skip(1).Should().OnlyContain(p => p.LifeTotal == 20);
        await TapFor(game, inn, ManaColor.Colorless);

        game.Script(game.Alice).QueueTargets([theirs]);
        var peaks = game.Enter(game.Alice, "Teetering Peaks");
        ((Permanent)peaks).IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        (theirs.Power, theirs.Toughness).Should().Be((4, 2));
        await TapFor(game, peaks, ManaColor.Red);

        await TapFor(game, game.Place(game.Alice, "Darksteel Citadel"), ManaColor.Colorless);
        var township = game.Place(game.Alice, "Gavony Township");
        await TapFor(game, township, ManaColor.Colorless);
        ((Permanent)township).Untap();
        game.AddMana(game.Alice, Pool);
        await ActivateAndResolve(game, game.Alice, township);
        (Counters(mine), Counters(theirs)).Should().Be((1, 0));

        var vault = game.Place(game.Alice, "Vault of the Archangel");
        await TapFor(game, vault, ManaColor.Colorless);
        ((Permanent)vault).Untap();
        game.AddMana(game.Alice, Pool);
        await ActivateAndResolve(game, game.Alice, vault);
        Keywords(game, mine).Should().Contain(["Deathtouch", "Lifelink"]);
        Keywords(game, theirs).Should().NotContain("Deathtouch");

        var cave = game.Place(game.Alice, "Cave of Temptation");
        await TapFor(game, cave, ManaColor.Colorless);
        await TapFor(game, cave, ManaColor.Blue);
        ((Permanent)cave).Untap();
        game.AddMana(game.Alice, Pool);
        await ActivateAndResolve(game, game.Alice, cave, theirs);
        Counters(theirs).Should().Be(2);
        cave.Zone.Should().Be(ZoneType.Graveyard);

        foreach (var (card, basic) in new[] { ("Bountiful Landscape", "Mountain"), ("Twisted Landscape", "Forest") })
        {
            var land = game.Place(game.Alice, card);
            await TapFor(game, land, ManaColor.Colorless);
            ((Permanent)land).Untap();
            var found = game.Place(game.Alice, basic, ZoneType.Library);
            await ActivateAndResolve(game, game.Alice, land);
            found.Zone.Should().Be(ZoneType.Battlefield);
            ((Permanent)found).IsTapped.Should().BeTrue();
            land.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheArtifacts_DoWhatTheyPrint(int seats)
    {
        using var game = Seats(seats);
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");

        var saw = await CastAndResolve(game, "Bone Saw");
        await ActivateAndResolve(game, game.Alice, saw, bears);
        (bears.Power, bears.Toughness).Should().Be((3, 2));

        var gear = await CastAndResolve(game, "Adventuring Gear");
        game.AddMana(game.Alice, Pool);
        await ActivateAndResolve(game, game.Alice, gear, bears);
        game.Enter(game.Players[^1], "Forest");
        await game.ResolveAsync();
        (bears.Power, bears.Toughness).Should().Be((3, 2), "another player's land is no landfall");
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        (bears.Power, bears.Toughness).Should().Be((5, 4));

        var drawn = game.Place(game.Alice, "Plains", ZoneType.Library);
        var prism = await CastAndResolve(game, "Prophetic Prism");
        drawn.Zone.Should().Be(ZoneType.Hand);
        await TapFor(game, prism, ManaColor.Blue);

        await TapFor(game, await CastAndResolve(game, "Copper Myr"), ManaColor.Green);

        var tote = await CastAndResolve(game, "Tinker's Tote");
        var gnomes = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken).ToList();
        gnomes.Should().HaveCount(2).And.OnlyContain(g => g.Name == "Gnome Token" && g.Power == 1 && g.Toughness == 1
            && g.HasType(CardType.Artifact) && g.HasSubtype(CardSubtype.Gnome));
        gnomes.Should().OnlyContain(g => CardColors.GetColors(g).Count == 0);
        game.AddMana(game.Alice, Pool);
        await ActivateAndResolve(game, game.Alice, tote);
        game.Alice.LifeTotal.Should().Be(23);
        game.Players.Skip(1).Should().OnlyContain(p => p.LifeTotal == 20);

        var overseer = await CastAndResolve(game, "Steel Overseer");
        ((Permanent)overseer).ClearSummoningSickness();
        await ActivateAndResolve(game, game.Alice, overseer);
        gnomes.Append(overseer).Should().OnlyContain(c => Counters(c) == 1);
        Counters(bears).Should().Be(0);

        foreach (var card in new[] { "Renegade Map", "Traveler's Amulet" })
        {
            var basic = game.Place(game.Alice, "Swamp", ZoneType.Library);
            var map = await CastAndResolve(game, card);
            ((Permanent)map).IsTapped.Should().Be(card == "Renegade Map");
            if (card == "Renegade Map") ((Permanent)map).Untap();
            game.AddMana(game.Alice, Pool);
            await ActivateAndResolve(game, game.Alice, map);
            basic.Zone.Should().Be(ZoneType.Hand);
            map.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreaturesAndSpells_DoWhatTheyPrint(int seats)
    {
        using var game = Seats(seats);
        var last = game.Players[^1];
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Creature)game.Place(last, "Ornithopter");

        Counters(await CastAndResolve(game, "Bloodrage Vampire")).Should().Be(0, "no opponent was dealt damage this turn");
        await CastAndResolve(game, "Shock", last);
        last.LifeTotal.Should().Be(18);
        var vampire = (Creature)await CastAndResolve(game, "Bloodrage Vampire");
        Counters(vampire).Should().Be(1, "bloodthirst counts damage to any opponent (CR 702.54a)");
        (vampire.Power, vampire.Toughness).Should().Be((4, 2));

        await CastAndResolve(game, "Prey Upon", bears, theirs);
        theirs.MarkedDamage.Should().Be(0, "2 damage destroyed the 0/2");
        theirs.Zone.Should().Be(ZoneType.Graveyard);

        var spirit = await CastAndResolve(game, "Selfless Spirit");
        Keywords(game, spirit).Should().Contain("Flying");
        await ActivateAndResolve(game, game.Alice, spirit);
        spirit.Zone.Should().Be(ZoneType.Graveyard);
        await CastAndResolve(game, "Shock", bears);
        bears.Zone.Should().Be(ZoneType.Battlefield, "indestructible (CR 702.12b)");
    }
}
