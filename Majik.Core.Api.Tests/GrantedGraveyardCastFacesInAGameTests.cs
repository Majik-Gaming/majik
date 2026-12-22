using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.CardData.Factories;
using Majik.Core.Game;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.34a, 702.138a, 709.3, 715.3a, 712.8 — a flashback or escape an effect
/// gives a card prices whichever spell of the card is cast, as it is cast.
/// </summary>
public sealed class GrantedGraveyardCastFacesInAGameTests
{
    private const string Giant = "Bonecrusher Giant";
    private const string Wear = "Wear // Tear";

    private static List<CastOption> Offers(TestGame game, Player player, ICard card)
    {
        var context = game.Context(player);
        var legal = PriorityLegalActions.Build(context).CastOptions!
            .Where(o => o.CardInstanceId == card.InstanceId).Select(o => o.Id).ToHashSet();
        return CastOptions.Candidates(player, context)
            .Where(o => o.Card.InstanceId == card.InstanceId && legal.Contains(o.Id)).ToList();
    }

    private static (string Id, string Cost)[] Priced(TestGame game, Player player, ICard card) =>
        Offers(game, player, card).Select(o => (o.Id, CastOptions.Braces(o.ManaCost))).ToArray();

    private static async Task<bool> Take(TestGame game, Player player, ICard card, string id, params object[] targets)
    {
        var way = Offers(game, player, card).Single(o => o.Id == id);
        foreach (var target in targets) game.Script(player).QueueTargets([target]);
        return await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative,
            AdditionalCosts: way.Additional, MdfcBackFace: way.BackFace));
    }

    private static Task<bool> Propose(TestGame game, ICard card, IAlternativeCost cost, params object[] targets)
    {
        foreach (var target in targets) game.Script(game.Alice).QueueTargets([target]);
        return game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: cost));
    }

    private static void Ready(TestGame game, string mana = "")
    {
        game.SetTurn(game.Alice);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
    }

    private static (ICard Artifact, ICard Enchantment) Targets(TestGame game) =>
        (game.Place(game.Bob, "Mind Stone"), game.Place(game.Bob, "Glorious Anthem"));

    private static Card Buried(TestGame game, string name, Player? player = null) =>
        (Card)game.Place(player ?? game.Alice, name, ZoneType.Graveyard);

    private static async Task<Card> Snapcaster(TestGame game, Card target)
    {
        var mage = game.Place(game.Alice, "Snapcaster Mage", ZoneType.Hand);
        Ready(game, "1U");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.CastAsync(game.Alice, mage)).Should().BeTrue();
        await game.ResolveAsync();
        return (Card)mage;
    }

    private static async Task<Card> Breach(TestGame game, params string[] fodder)
    {
        foreach (var name in fodder.Length > 0 ? fodder : ["Plains", "Island", "Swamp"]) Buried(game, name);
        Ready(game);
        // Underworld Breach's grant is wired only with the game's bus.
        var breach = game.Enter(game.Alice, UnderworldBreachFactory.Create(
            game.Alice, game.Services.EventBus, triggers: null));
        await game.ResolveAsync();
        return breach;
    }

    [Fact]
    public async Task AGrantedFlashback_OffersEachHalfOfASplitCard_AtItsOwnCost()
    {
        using var game = new TestGame();
        Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);
        Ready(game, "RRWW");

        Priced(game, game.Alice, split).Should().BeEquivalentTo(
            new[] { ("flashback-granted-split-left", "{1}{R}"), ("flashback-granted-split-right", "{W}") });
    }

    [Theory]
    [InlineData("flashback-granted-split-left", "1R")]
    [InlineData("flashback-granted-split-right", "W")]
    public async Task AGrantedFlashback_CastsOneHalf_ForThatHalf_AndExilesIt(string id, string mana)
    {
        using var game = new TestGame();
        var (artifact, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);
        var target = id.EndsWith("left") ? artifact : enchantment;
        Ready(game, mana);

        (await Take(game, game.Alice, split, id, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        split.Zone.Should().Be(ZoneType.Exile);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    // CR 118.9, 702.34a — the joined cost, the other half's and a fused cast are no price.
    [Fact]
    public async Task AGrantedFlashback_RefusesEveryOtherPrice()
    {
        using var game = new TestGame();
        var (artifact, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);
        Ready(game, "RRRWWW");
        var spec = SplitCards.For(split)!;

        (await Propose(game, split, new FlashbackAlternativeCost(ManaCost.Parse("{1}{W}{R}")), artifact)).Should().BeFalse();
        (await Propose(game, split, new FlashbackAlternativeCost(ManaCost.Parse("{W}")), artifact)).Should().BeFalse();
        (await Propose(game, split, new SplitCardCastCost(spec, fused: false)
        { Permission = new FlashbackAlternativeCost(ManaCost.Parse("{1}{R}")) }, enchantment)).Should().BeFalse();
        (await Propose(game, split, new SplitCardCastCost(spec, fused: true)
        { Permission = new FlashbackAlternativeCost(split.ManaCostValue) }, artifact, enchantment)).Should().BeFalse();
        (await Propose(game, split, new SplitCardCastCost(spec, fused: false), enchantment)).Should().BeFalse();
        split.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.34a, 608.2b — a countered flashback half is exiled too.
    [Fact]
    public async Task AGrantedFlashbackHalf_WhoseTargetIsGone_IsExiled()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);
        Ready(game, "W");
        (await Take(game, game.Alice, split, "flashback-granted-split-right", enchantment)).Should().BeTrue();

        game.Place(game.Bob, (Card)enchantment, ZoneType.Graveyard);
        await game.ResolveAsync();

        split.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 514.2 — the grant ends; the offer made before it cannot be taken.
    [Fact]
    public async Task AGrantedFlashbackThatEnded_IsRefused()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);
        Ready(game, "W");
        var way = Offers(game, game.Alice, split).Single(o => o.Id == "flashback-granted-split-right");

        await game.BeginStepAsync(StepStateType.Cleanup);
        Ready(game, "W");

        Offers(game, game.Alice, split).Should().BeEmpty();
        (await Propose(game, split, way.Alternative!, enchantment)).Should().BeFalse();
    }

    [Fact]
    public async Task AGrantedEscape_OffersEachHalf_AndCastsOne()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        await Breach(game);
        Ready(game, "RRWW");

        Priced(game, game.Alice, split).Should().BeEquivalentTo(
            new[] { ("escape-granted-split-left", "{1}{R}"), ("escape-granted-split-right", "{W}") });
        Ready(game);
        (await Take(game, game.Alice, split, "escape-granted-split-right", enchantment)).Should().BeTrue();
        await game.ResolveAsync();

        enchantment.Zone.Should().Be(ZoneType.Graveyard);
        split.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(3);
    }

    // CR 715.3, 715.3d, 702.138a — the Adventure escapes; its exile then casts the creature.
    [Fact]
    public async Task AGrantedEscape_CastsTheAdventure()
    {
        using var game = new TestGame();
        var giant = Buried(game, Giant);
        await Breach(game);
        Ready(game, "RRR");

        Priced(game, game.Alice, giant).Should().BeEquivalentTo(
            new[] { ("escape-granted", "{2}{R}"), ("escape-granted-adventure", "{1}{R}") });
        Ready(game);
        (await Take(game, game.Alice, giant, "escape-granted-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        giant.Zone.Should().Be(ZoneType.Exile);
        Ready(game, "2R");
        Priced(game, game.Alice, giant).Should().Equal(("exile", "{2}{R}"));
    }

    [Fact]
    public async Task AGrantedEscape_CastsABackSpellFace()
    {
        using var game = new TestGame();
        var birgi = Buried(game, "Birgi, God of Storytelling");
        await Breach(game);
        Ready(game, "4RRR");

        Priced(game, game.Alice, birgi).Should().BeEquivalentTo(
            new[] { ("escape-granted", "{2}{R}"), ("escape-granted-back-face", "{4}{R}") });
        (await Take(game, game.Alice, birgi, "escape-granted-back-face")).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Harnfel, Horn of Bounty");
    }

    // CR 702.138a — the granter left between the offer and the cast.
    [Fact]
    public async Task AnEscapeWhoseGranterLeft_IsRefused()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        var breach = await Breach(game);
        Ready(game, "W");
        var way = Offers(game, game.Alice, split).Single(o => o.Id == "escape-granted-split-right");

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(breach, ZoneType.Battlefield, ZoneType.Graveyard);

        Offers(game, game.Alice, split).Should().BeEmpty();
        (await Propose(game, split, way.Alternative!, enchantment)).Should().BeFalse();
    }

    // CR 702.34a — flashback casts only an instant or sorcery spell.
    [Fact]
    public async Task AGrantedFlashback_OffersNoCreatureFace()
    {
        using var game = new TestGame();
        var giant = Buried(game, Giant);
        giant.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        Ready(game, "RRR");

        Priced(game, game.Alice, giant).Should().Equal(("flashback-granted-adventure", "{1}{R}"));
        (await Propose(game, giant, new FlashbackAlternativeCost(ManaCost.Parse("{2}{R}")))).Should().BeFalse();
    }

    // CR 702.34a, 715.3d — an Adventure flashed back is exiled, and its exile casts the creature.
    [Fact]
    public async Task AFlashedBackAdventure_IsExiled_AndItsCreatureMayBeCast()
    {
        using var game = new TestGame();
        var giant = Buried(game, Giant);
        giant.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        Ready(game, "1R");

        (await Take(game, game.Alice, giant, "flashback-granted-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        giant.Zone.Should().Be(ZoneType.Exile);
        Ready(game, "2R");
        Priced(game, game.Alice, giant).Should().Equal(("exile", "{2}{R}"));
    }

    // CR 118.9, 118.9a — a free flashback is free for each half, beside the paid one.
    [Fact]
    public async Task AFreeGrantedFlashback_IsFreeForEachHalf()
    {
        using var game = new TestGame();
        Targets(game);
        var split = Buried(game, Wear);
        split.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        split.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost);
        Ready(game, "RRWW");

        Priced(game, game.Alice, split).Should().BeEquivalentTo(new[]
        {
            ("flashback-granted-split-left", "{1}{R}"), ("flashback-granted-split-right", "{W}"),
            ("flashback-granted-free-split-left", "{0}"), ("flashback-granted-free-split-right", "{0}"),
        });
    }

    // CR 702.33a, 601.2b — kicker is announced with a granted cast too.
    [Fact]
    public async Task AGrantedFlashback_MayBeKicked()
    {
        using var game = new TestGame();
        Targets(game);
        var roil = Buried(game, "Vines of Vastwood");
        await Snapcaster(game, roil);
        Ready(game, "GG");

        Priced(game, game.Alice, roil).Should().BeEquivalentTo(
            new[] { ("flashback-granted", "{G}"), ("flashback-granted-kicked", "{G}{G}") });
    }

    // CR 702.138a, 601.2h — which cards an escaping half or Adventure exiles is the player's choice.
    [Theory]
    [InlineData(Wear, "escape-granted-split-right", "W")]
    [InlineData(Giant, "escape-granted-adventure", "1R")]
    public async Task AGrantedEscapeOfAFace_ExilesTheCardsThePlayerChose(string name, string id, string mana)
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var card = Buried(game, name);
        await Breach(game, "Plains", "Island", "Swamp", "Mountain", "Forest");
        Ready(game, mana);
        string[] picked = ["Island", "Mountain", "Forest"];
        game.Script(game.Alice).QueueChoice(offered =>
        {
            offered.Should().NotContain(card, "the card being cast is not one of the other cards");
            return offered.Where(c => picked.Contains(((ICard)c).Name)).ToArray();
        });

        (await Take(game, game.Alice, card, id, name == Giant ? game.Bob : enchantment)).Should().BeTrue();

        game.Alice.Zones.Exile.GetCards().Select(c => c.Name).Should().BeEquivalentTo(picked);
        game.Alice.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Contain(["Plains", "Swamp"]);
    }

    // CR 709.5, 702.138a — a Room escapes as either door, at that door's cost.
    [Fact]
    public async Task AGrantedEscape_CastsEitherDoorOfARoom()
    {
        using var game = new TestGame();
        var room = Buried(game, "Bottomless Pool // Locker Room");
        await Breach(game);
        Ready(game, "4UU");

        Priced(game, game.Alice, room).Should().BeEquivalentTo(
            new[] { ("escape-granted-split-left", "{U}"), ("escape-granted-split-right", "{4}{U}") });
        (await Take(game, game.Alice, room, "escape-granted-split-right")).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Locker Room");
        game.Alice.Zones.Exile.GetCards().Should().HaveCount(3);
    }

    // CR 702.33a, 702.34a — the kicked cast pays both costs and is exiled.
    [Fact]
    public async Task AKickedGrantedFlashback_PaysBothCosts_AndIsExiled()
    {
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var vines = Buried(game, "Vines of Vastwood");
        await Snapcaster(game, vines);
        Ready(game, "GG");

        (await Take(game, game.Alice, vines, "flashback-granted-kicked", bear)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        bear.Power.Should().Be(6);
        vines.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 108.3, 702.34a — "your graveyard": no other seat is offered the card.
    [Fact]
    public async Task AGrantedFlashback_IsOnlyItsOwners_AtThreeSeats()
    {
        using var game = new TestGame(carol: new());
        Targets(game);
        var split = Buried(game, Wear);
        await Snapcaster(game, split);

        foreach (var other in game.Players.Where(p => p != game.Alice))
        {
            game.SetTurn(other);
            game.AddMana(other, "RRWW");
            Offers(game, other, split).Should().BeEmpty();
        }
    }

    // The bot's list, its probes and a copy of the game read the same answer.
    [Fact]
    public async Task ABot_AndAFork_ReadTheSameFaces()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = Buried(game, Wear);
        var giant = Buried(game, Giant);
        await Breach(game);
        await Snapcaster(game, split);
        Ready(game, "RRRRWW");

        var probe = new AlternativeCostProbeRegistry([
            new RuntimeFlashbackAltCostProbe(), new EscapeAltCostProbe(EscapeAltCostProbe.DefaultLookup)]);
        probe.CandidatesFor(split, game.Alice, game.Context(game.Alice))
            .Select(c => c.AlternativeManaCost.ToBraceString())
            .Should().BeEquivalentTo("{1}{R}", "{W}", "{1}{R}", "{W}");
        probe.CandidatesFor(giant, game.Alice, game.Context(game.Alice))
            .Select(c => c.AlternativeManaCost.ToBraceString())
            .Should().BeEquivalentTo("{2}{R}", "{1}{R}");

        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var open = fork.Driver.Open();
        var alice = fork.State.PlayerFor(game.Alice);
        fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
        StartingMana.AddManaToPool(alice, ManaCost.Parse("RRRRWW"));
        CastOptions.Candidates(alice, fork.Driver.ContextFor(alice))
            .Where(o => o.Card.InstanceId == split.InstanceId)
            .Select(o => (o.Id, CastOptions.Braces(o.ManaCost))).Should().BeEquivalentTo(new[]
            {
                ("flashback-granted-split-left", "{1}{R}"), ("flashback-granted-split-right", "{W}"),
                ("escape-granted-split-left", "{1}{R}"), ("escape-granted-split-right", "{W}"),
            });

        var probed = probe.CandidatesFor(split, game.Alice, game.Context(game.Alice))
            .First(c => c is SplitCardCastCost);
        (await Propose(game, split, probed, enchantment)).Should().BeTrue();
    }
}
