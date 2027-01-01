using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// The driver's opening-hand check (CR 103.5, 103.6a): one <see cref="OpeningHandCheckEvent"/> per player after
/// mulligans, and an accepted Leyline is put onto the battlefield without being cast. Order, reveals and declines are
/// played in OpeningHandActionsInAGameTests.
/// </summary>
public class OpeningHandLeylineTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // ---- The cards ----

    [Fact]
    public void EveryLeyline_HasAnOpeningHandAction()
    {
        foreach (var card in (ICard[])[
            LeylineOfTheVoidFactory.Create(_alice), NamedCardFactory.Create("Leyline of Sanctity", _alice),
            LeylineOfLightningFactory.Create(_alice),
            NamedCardFactory.Create("Leyline of Combustion", _alice)])
            card.Abilities.OfType<OpeningHandAbility>().Should().ContainSingle().Which.Action.Effect.Should().BeNull();
    }

    [Theory]
    [InlineData("Leyline of Sanctity", "{2}{W}{W}")]
    [InlineData("Leyline of Lightning", "{2}{R}{R}")]
    [InlineData("Leyline of Combustion", "{2}{R}{R}")]
    public void Leyline_HasIdentity(string name, string cost)
    {
        var card = NamedCardFactory.Create(name, _alice);
        card.Name.Should().Be(name);
        card.ManaCost.Should().Be(cost);
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
    }

    [Fact]
    public void AnUnprintedLeylineHasNoOpeningAction()
    {
        // CR 103.6a. A former test fixture had a production factory despite having no printed card.
        var card = NamedCardFactory.Create("Leyline of Anguish", _alice);
        Assert.Empty(card.Abilities.OfType<OpeningHandAbility>());
    }

    // ---- GameDriver-level integration ----

    [Fact]
    public async Task GameDriver_PublishesOpeningHandCheck_OncePerPlayer_AfterMulligan()
    {
        var bus = _game.Services.EventBus;
        var checks = new List<OpeningHandCheckEvent>();
        bus.Subscribe<OpeningHandCheckEvent>(evt => checks.Add(evt));

        Seed(_alice, 30);
        Seed(_bob, 30);

        var driver = _game.Game.Drive(
            new Dictionary<Player, IPlayerAgent>
            {
                [_alice] = new DeterministicBotAgent(),
                [_bob] = new DeterministicBotAgent(),
            },
            new GameRandom(7));

        await driver.RunGameAsync(maxTurns: 1);

        // One check per player — no duplicates, no skips.
        checks.Should().HaveCount(2);
        checks.Select(c => c.Player).Should().Contain(new[] { _alice, _bob });
        // Each carries a 7-card opening hand (no mulligans taken by the
        // deterministic bot in this fixture; the snapshot reflects the
        // hand size at event-publish time, after London-mulligan
        // resolution).
        checks.Should().AllSatisfy(c => c.OpeningHand.Count.Should().Be(7));
    }

    [Fact]
    public async Task GameDriver_LeylineInOpeningHand_LandsOnBattlefieldBeforeTurnOne()
    {
        // Real game-start flow: Alice's entire library is Leylines (so
        // post-shuffle, post-draw the opening hand is guaranteed to be
        // 7 Leylines); the scripted agent answers yes when prompted;
        // by turn 0 every Leyline is on her battlefield.

        // Seed Alice with 30 Leylines — every library slot is a Leyline
        // so the post-shuffle opening hand is guaranteed to contain 7.
        for (var i = 0; i < 30; i++)
        {
            var leyline = LeylineOfTheVoidFactory.Create(_alice);
            _game.Place(_alice, leyline, ZoneType.Library);
            leyline.SetWasCast(true); // Detect a stale cast flag surviving the opening placement.
        }
        Seed(_bob, 30);

        var agent = new ScriptedAgent();
        agent.QueueMulligan(MulliganDecision.Keep);
        for (var i = 0; i < 7; i++) agent.QueueYesNo(true);

        var driver = _game.Game.Drive(
            new Dictionary<Player, IPlayerAgent>
            {
                [_alice] = agent,
                [_bob] = new DeterministicBotAgent(),
            },
            new GameRandom(11));

        await driver.RunGameAsync(maxTurns: 0);

        _alice.Zones.Battlefield.GetCards()
            .Count(c => c.Name == "Leyline of the Void")
            .Should().Be(7, "every accepted Leyline in the opening hand should land on the battlefield at game start");
        _alice.Zones.Battlefield.GetCards().OfType<Card>().Should().OnlyContain(card => !card.WasCast,
            "a card that begins on the battlefield was not cast (CR 103.6a)");
    }

    [Fact]
    public async Task GameDriver_LeylineAfterMulligan_StillPromptedFromPostMulliganHand()
    {
        // CR 103.5 — the opening-hand check fires AFTER mulligan
        // resolution. Use an all-Leyline library so we don't depend on
        // shuffle ordering: mulligan once, then keep — every card in
        // every drawn hand is a Leyline, and the check fires once
        // against the post-mulligan hand (size 6 after bottoming 1).
        var bus = _game.Services.EventBus;

        var checks = new List<OpeningHandCheckEvent>();
        bus.Subscribe<OpeningHandCheckEvent>(evt => checks.Add(evt));

        for (var i = 0; i < 30; i++)
        {
            var leyline = NamedCardFactory.Create("Leyline of Sanctity", _alice);
            _game.Place(_alice, leyline, ZoneType.Library);
        }
        Seed(_bob, 30);

        var agent = new ScriptedAgent();
        agent.QueueMulligan(MulliganDecision.Mulligan); // first hand → mulligan
        agent.QueueMulligan(MulliganDecision.Keep);     // second hand → keep
        agent.QueueCardsToBottom(hand => new[] { hand[0] }); // bottom 1
        // 6 yes-answers (one per Leyline post-bottom).
        for (var i = 0; i < 6; i++) agent.QueueYesNo(true);

        var driver = _game.Game.Drive(
            new Dictionary<Player, IPlayerAgent>
            {
                [_alice] = agent,
                [_bob] = new DeterministicBotAgent(),
            },
            new GameRandom(13));

        await driver.RunGameAsync(maxTurns: 0);

        // Exactly one check fires per player, AFTER mulligan resolution.
        var aliceCheck = checks.Single(c => c.Player == _alice);
        aliceCheck.OpeningHand.Count.Should().Be(6,
            "post-mulligan hand was 6 cards (drew 7, bottomed 1) — event fires AFTER bottom");

        _alice.Zones.Battlefield.GetCards()
            .Count(c => c.Name == "Leyline of Sanctity")
            .Should().Be(6, "opening-hand check fires AFTER mulligan resolves");
    }

    // ---- Helpers ----

    private void Seed(Player p, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var c = NamedCardFactory.Create("Mountain", p);
            _game.Place(p, c, ZoneType.Library);
        }
    }

}
