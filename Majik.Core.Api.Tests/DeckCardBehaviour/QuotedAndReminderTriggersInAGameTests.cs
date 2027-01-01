using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5983 — CR 113.1-113.3, 207.2a: "dies, draw a card" inside a quoted ability
/// is the ability of the object it is given to, and inside reminder text it is
/// no ability at all, so it never binds to the card that prints it. Ingest, the
/// keyword a binder read off its reminder text, is bound from the keyword line
/// (CR 702.115a).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("Checks trigger ownership for quoted text, reminder text, copied permanents and control changes.")]
public sealed class QuotedAndReminderTriggersInAGameTests
{
    private static TestGame Stocked(TestGame game)
    {
        foreach (var player in game.Players)
            foreach (var name in ScenarioKit.Library)
                game.Place(player, name, ZoneType.Library);
        return game;
    }

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    /// <summary>The card is put onto the battlefield: its owner's, Bob's by a control change, or a token copy.</summary>
    private static async Task<Permanent> Put(TestGame game, string name, string position)
    {
        if (position == "stolen") return ScenarioKit.Steal(game, game.Alice, game.Bob, name);
        var card = (Permanent)game.Place(game.Alice, name);
        if (position == "plain") return card;

        var before = game.Alice.Zones.Battlefield.GetCards().ToHashSet();
        game.PushSpell(game.Alice, new Sorcery("Copy probe", "{0}"),
            new Effect("copy", async ctx => await TokenFactory.CreateCopiesAsync(card, ctx.Controller, ctx)));
        await game.ResolveAsync();
        var copy = game.Alice.Zones.Battlefield.GetCards().Where(c => !before.Contains(c)).OfType<Permanent>().Single();
        ScenarioKit.Leave(game, card, ZoneType.Exile);
        return copy;
    }

    private static async Task Die(TestGame game, ICard card)
    {
        ScenarioKit.Leave(game, card);
        await game.ResolveAsync();
    }

    // ── The death draws printed inside a grant or a reminder ────────────

    public static TheoryData<string, string> Positions(params string[] names)
    {
        var data = new TheoryData<string, string>();
        foreach (var name in names)
            foreach (var position in new[] { "plain", "stolen", "copy" })
                data.Add(name, position);
        return data;
    }

    public static TheoryData<string, string> Grantors() =>
        Positions("Expedition Diviner", "Oculus Whelp", "Girder Goons");

    [Theory]
    [MemberData(nameof(Grantors))]
    public async Task ADeathDrawInAGrantOrAReminder_IsNotTheCardsOwn(string name, string position)
    {
        using var game = Stocked(new TestGame());
        var card = await Put(game, name, position);

        await Die(game, card);

        Hand(game.Alice).Should().Be(0);
        Hand(game.Bob).Should().Be(0);
    }

    /// <summary>The positive control: a death draw the card prints as its own, for whoever controlled it.</summary>
    [Theory]
    [InlineData("plain")]
    [InlineData("stolen")]
    [InlineData("copy")]
    public async Task ADeathDrawTheCardPrintsAsItsOwn_DrawsOnceForItsController(string position)
    {
        using var game = Stocked(new TestGame());
        var card = await Put(game, "Spore Crawler", position);
        var controller = card.Controller!;

        await Die(game, card);

        Hand(controller).Should().Be(1);
        Hand(controller == game.Alice ? game.Bob : game.Alice).Should().Be(0);
    }

    // CR 603.10a. The conditional grant is present immediately before death only
    // when the Diviner's controller also controls another Wizard.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDivinersConditionalGrant_DrawsOnlyWithAnotherWizardYouControl(bool mine)
    {
        using var game = Stocked(new TestGame(playersGame: true));
        game.Place(mine ? game.Alice : game.Bob, "Fugitive Wizard");
        var diviner = game.Place(game.Alice, "Expedition Diviner", ZoneType.Hand);
        game.AddMana(game.Alice, "3U");
        (await game.CastAsync(game.Alice, diviner)).Should().BeTrue();
        await game.ResolveAsync();

        await Die(game, diviner);

        Hand(game.Alice).Should().Be(mine ? 1 : 0);
        Hand(game.Bob).Should().Be(0);
    }

    [Theory]
    [InlineData("Oculus Whelp", "2U")]
    [InlineData("Rabid Attack", "1B")]
    [InlineData("Fall of Gil-galad", "1GG")]
    public async Task ACardWhoseGrantIsNotRun_IsStillRefusedInAPlayersGame(string name, string mana)
    {
        using var game = Stocked(new TestGame(playersGame: true));
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);

        (await game.CastAsync(game.Alice, card, bears)).Should().BeFalse();
    }

    /// <summary>An Aura that is attached to nothing is put into the graveyard (CR 704.5m). It gave the draw to the
    /// creature it enchants, and kept none for itself.</summary>
    [Fact]
    public async Task InfernalScarring_PutIntoTheGraveyard_DrawsNothing()
    {
        using var game = Stocked(new TestGame());
        var aura = game.Place(game.Alice, "Infernal Scarring");

        game.CheckStateBasedActions();
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        Hand(game.Alice).Should().Be(0);
    }

    /// <summary>Chapter III's draw is the targeted creature's until end of turn, never the Saga's (CR 715.4: the
    /// Saga is sacrificed after it). The chapter itself is not run yet, so the creature draws nothing either, then or
    /// after the turn.</summary>
    [Fact]
    public async Task FallOfGilGalad_Sacrificed_DrawsNothing()
    {
        using var game = Stocked(new TestGame());
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var saga = await game.EnterAsync(game.Alice, "Fall of Gil-galad");
        await game.ResolveAsync();
        foreach (var turn in new[] { 3, 5 })
        {
            game.Script(game.Alice).QueueTargets([bears]);
            game.Script(game.Alice).QueueTargets([]);
            await game.RunTurnAsync(game.Alice, turn);
        }

        saga.Zone.Should().Be(ZoneType.Graveyard, "the Saga is done");
        Hand(game.Alice).Should().Be(2, "one card for each of the two draw steps");

        game.SetTurn(game.Alice, StepStateType.PreCombatMain, 7);
        await Die(game, bears);
        Hand(game.Alice).Should().Be(2);
    }

    /// <summary>CR 702.152a — blitz gives the death draw. Only a creature whose blitz cost was paid has it, once
    /// (the cost itself is not offered yet, #4859, so the test marks it paid).</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ABlitzedCreature_DrawsOnce_AndOneThatWasNotBlitzed_DrawsNothing(bool blitzed, int drawn)
    {
        using var game = Stocked(new TestGame());
        var underdog = (Permanent)game.Place(game.Alice, "Tenacious Underdog");
        underdog.PricePaid = blitzed ? Costs.AlternativePriceKeyword.Blitz : null;

        await Die(game, underdog);

        Hand(game.Alice).Should().Be(drawn);
    }

    [Fact]
    public async Task TheCardsOwnDeathTrigger_BesideBlitz_StillRuns()
    {
        using var game = Stocked(new TestGame());
        var card = game.Place(game.Alice, "Riveteers Requisitioner");

        await Die(game, card);

        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle()
            .Which.HasSubtype(CardSubtype.Treasure).Should().BeTrue();
        Hand(game.Alice).Should().Be(0);
    }

    [Fact]
    public async Task TheCardsOwnEntersTrigger_BesideBlitz_StillRuns()
    {
        using var game = Stocked(new TestGame());
        var card = await game.EnterAsync(game.Alice, "Workshop Warchief");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(23);
        await Die(game, card);
        Hand(game.Alice).Should().Be(0);
    }

    // ── Ingest ──────────────────────────────────────────────────────────

    private static async Task Attack(TestGame game, Permanent attacker, Player defender)
    {
        var controller = attacker.Controller!;
        game.Script(controller).QueueAttackers(new CombatPlan([new((Creature)attacker, defender)]));
        await game.RunTurnAsync(controller);
    }

    private static ICard Top(Player player) => player.Zones.Library.GetCards().First();

    [Theory]
    [InlineData("Culling Drone")]
    [InlineData("Benthic Infiltrator")]
    [InlineData("Dominator Drone")]
    [InlineData("Ruination Guide")]
    public async Task Ingest_TheDamagedPlayerExilesTheirTopCard_Once(string name)
    {
        using var game = Stocked(new TestGame());
        var drone = (Permanent)game.Place(game.Alice, name);
        var top = Top(game.Bob);

        drone.Abilities.OfType<TriggeredAbility>().Count(t => t.KeywordName == "Ingest").Should().Be(1);
        await Attack(game, drone, game.Bob);

        game.Bob.Zones.Exile.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
        game.Alice.Zones.Exile.GetCards().Should().BeEmpty();
    }

    [Theory]
    [InlineData("stolen")]
    [InlineData("copy")]
    public async Task Ingest_OfAStolenOrCopiedCreature_ActsOnTheDamagedPlayer(string position)
    {
        using var game = Stocked(new TestGame());
        var drone = await Put(game, "Culling Drone", position);
        var controller = drone.Controller!;
        var defender = controller == game.Alice ? game.Bob : game.Alice;
        var top = Top(defender);

        await Attack(game, drone, defender);

        defender.Zones.Exile.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
    }

    [Fact]
    public async Task Ingest_AtThreeSeats_ExilesOnlyForTheAttackedPlayer()
    {
        using var game = Stocked(new TestGame(carol: new()));
        var drone = (Permanent)game.Place(game.Alice, "Culling Drone");
        var top = Top(game.Carol);

        await Attack(game, drone, game.Carol);

        game.Carol.Zones.Exile.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);
        game.Bob.Zones.Exile.GetCards().Should().BeEmpty();
    }
}
