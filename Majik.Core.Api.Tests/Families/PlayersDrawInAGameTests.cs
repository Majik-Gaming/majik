using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Target player draws", "target opponent draws" and "each player draws" (CR 115, 121.2, 121.2c): three seats,
/// seat two or three active and seat three casting, so turn order differs from seat order.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("turn order with a dredge, a leave, a short library, a prohibited draw, a replaced count and a copy with a new target")]
public sealed class PlayersDrawInAGameTests
{
    private const string Mana = "UUUUUUUUWW";

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;
    private Player[] Everyone => [Alice, Bob, Carol];

    private void Stock(int cards, params Player[] players)
    {
        foreach (var player in players.Length == 0 ? Everyone : players)
            for (var i = 0; i < cards; i++) _game.Place(player, "Island", ZoneType.Library);
    }

    private Card InHand(string name, Player owner)
    {
        _game.AddMana(owner, Mana);
        return _game.Place(owner, name, ZoneType.Hand);
    }

    private Card Fixture(string cost, string? target, EffectDef effect)
    {
        _game.AddMana(Carol, Mana);
        var definition = CardDefinition.Instant("Fixture Draw", cost).Spell(t => { if (target is not null) t.Target(target); }, effect).Build();
        return _game.Place(Carol, (Card)DefinitionBuild.Build(definition, Carol), ZoneType.Hand);
    }

    private int Held(Player player) => player.Zones.Hand.GetCards().Count();

    private async Task CastOnBobsTurnAsync(Card spell, params object[] targets)
    {
        _game.SetTurn(Bob);
        (await _game.CastAsync(Carol, spell, targets)).Should().BeTrue($"{spell.Name} is cast");
    }

    // A sorcery is cast in its caster's own main phase (CR 307.1): the turn order is then Carol, Alice, Bob.
    private async Task CastOnOwnTurnAsync(Card spell, params object[] targets)
    {
        _game.SetTurn(Carol);
        (await _game.CastAsync(Carol, spell, targets)).Should().BeTrue($"{spell.Name} is cast");
    }

    // ── Each player ─────────────────────────────────────────────────────

    [Fact]
    [Validates("Vision Skeins", 1)]
    public async Task VisionSkeins_EachPlayerDrawsInTurnOrderFromTheActivePlayer()
    {
        Stock(3);
        var drawn = _game.Record<CardDrawnEvent>();

        await CastOnBobsTurnAsync(InHand("Vision Skeins", Carol));
        await _game.ResolveAsync();

        drawn.Select(e => e.Player.Name).Should().Equal(Bob.Name, Bob.Name, Carol.Name, Carol.Name, Alice.Name, Alice.Name);
        Everyone.Select(Held).Should().Equal(2, 2, 2);
    }

    /// <summary>"Each player draws X cards."</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public async Task EachPlayerDrawsTheAnnouncedX(int x)
    {
        Stock(4);
        var drawn = _game.Record<CardDrawnEvent>();
        _game.Script(Carol).QueueX(x);

        await CastOnOwnTurnAsync(Fixture("{X}{U}", null, new EffectDef.PlayersDraw(
            new Drawers.Each(DamagedPlayers.Each), QuantityDef.AnnouncedX)));
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(x, x, x);
        drawn.Should().HaveCount(3 * x);
    }

    [Fact]
    public async Task EachOpponentDraws_ItsControllerDoesNot()
    {
        Stock(3);
        var drawn = _game.Record<CardDrawnEvent>();

        await CastOnBobsTurnAsync(Fixture("{U}", null, new EffectDef.PlayersDraw(
            new Drawers.Each(DamagedPlayers.Opponents), QuantityDef.Of(1))));
        await _game.ResolveAsync();

        drawn.Select(e => e.Player.Name).Should().Equal(Bob.Name, Alice.Name);
    }

    /// <summary>"Target player draws a card for each creature you control": "you" is the caster, counted once
    /// (CR 109.5, 608.2h), whoever draws.</summary>
    [Fact]
    public async Task ACountedNumberIsCountedForTheCaster()
    {
        Stock(5);
        for (var i = 0; i < 2; i++) _game.Place(Carol, "Grizzly Bears");
        for (var i = 0; i < 4; i++) _game.Place(Alice, "Grizzly Bears");

        await CastOnBobsTurnAsync(Fixture("{U}", "target player", new EffectDef.PlayersDraw(
            new Drawers.Target(0), new QuantityDef.CountOf(new Affected.Each(Selector.Permanents(
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl))))), Alice);
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(2, 0, 0);
    }

    /// <summary>CR 704.3, 704.5b — nothing is checked until the spell has resolved: the last player still draws, and the two
    /// with short libraries lose together.</summary>
    [Fact]
    [Validates("Vision Skeins", 1)]
    public async Task EachPlayer_AShortLibraryLosesOnlyAfterEveryoneHasDrawn()
    {
        Stock(1, Bob, Carol);
        Stock(3, Alice);

        await CastOnBobsTurnAsync(InHand("Vision Skeins", Carol));
        await _game.ResolveAsync();
        _game.CheckStateBasedActions();

        Held(Alice).Should().Be(2);
        (Bob.HasLost, Carol.HasLost, Alice.HasLost).Should().Be((true, true, false));
    }

    /// <summary>CR 101.2, 121.3 — a player who can't draw stops nobody else.</summary>
    [Fact]
    [Validates("Vision Skeins", 1)]
    public async Task EachPlayer_OneWhoCannotDrawStopsNobodyElse()
    {
        Stock(3);
        _game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => ReferenceEquals(intent.Player, Bob), (_, _) => null));

        await CastOnBobsTurnAsync(InHand("Vision Skeins", Carol));
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(2, 0, 2);
    }

    /// <summary>CR 121.2a, 614.5 — the number is replaced once for each player, before their draws.</summary>
    [Fact]
    [Validates("Vision Skeins", 1)]
    public async Task EachPlayer_TheNumberIsReplacedOnceForEachPlayer()
    {
        Stock(3);
        var counts = new List<string>();
        _game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (_, _) => true, (intent, _) => { counts.Add($"{intent.Player.Name} {intent.Count}"); return intent; }));

        await CastOnBobsTurnAsync(InHand("Vision Skeins", Carol));
        await _game.ResolveAsync();

        counts.Should().Equal($"{Bob.Name} 2", $"{Carol.Name} 2", $"{Alice.Name} 2");
    }

    /// <summary>CR 800.4a — a player who leaves while their draw is being replaced makes no more of them.</summary>
    [Fact]
    [Validates("Vision Skeins", 1)]
    public async Task EachPlayer_APlayerWhoLeavesPartWayDrawsNoMore()
    {
        Stock(3);
        var attempts = 0;
        _game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => ReferenceEquals(intent.Player, Bob),
            (intent, _) =>
            {
                attempts++;
                _game.Game.Leave(Bob, Majik.Core.Game.LeaveReason.Conceded);
                return intent;
            }));
        var drawn = _game.Record<CardDrawnEvent>();

        await CastOnBobsTurnAsync(InHand("Vision Skeins", Carol));
        await _game.ResolveAsync();

        attempts.Should().Be(1);
        drawn.Select(e => e.Player.Name).Should().Equal(Carol.Name, Carol.Name, Alice.Name, Alice.Name);
    }

    /// <summary>CR 121.2c, 121.6b, 702.52a: four seats, the third active. Each player finishes their draws in turn order, and
    /// the one who may dredge is asked, not the caster. Only the first of that player's draws is replaced.</summary>
    [Fact]
    public async Task EachPlayer_AFourthSeatDredgesItsOwnFirstDrawInItsPlace()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        foreach (var player in game.Players)
            for (var i = 0; i < 9; i++) game.Place(player, "Island", ZoneType.Library);
        var imp = game.Place(dave, "Stinkweed Imp", ZoneType.Graveyard);
        game.AddMana(game.Alice, Mana);
        var spell = game.Place(game.Alice, "Vision Skeins", ZoneType.Hand);
        game.SetTurn(game.Carol);
        game.Script(dave).QueueYesNo(true);
        var order = new List<string>();
        // Where the dredge card is at each draw shows when it was dredged.
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => order.Add($"{e.Player.Name} {imp.Zone}"));

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        order.Should().Equal("Carol Graveyard", "Carol Graveyard", "Dave Hand", "Alice Hand", "Alice Hand", "Bob Hand", "Bob Hand");
        imp.Zone.Should().Be(ZoneType.Hand);
        dave.Zones.Library.Count.Should().Be(9 - 5 - 1);
        game.Players.Select(Held).Should().Equal(2, 2, 2, 2);
    }

    // ── Target player ───────────────────────────────────────────────────

    [Fact]
    [Validates("Inspiration", 1)]
    public async Task Inspiration_TheTargetPlayerDrawsTwo()
    {
        Stock(3);

        await CastOnBobsTurnAsync(InHand("Inspiration", Carol), Alice);
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(2, 0, 0);
    }

    /// <summary>CR 608.2b, 800.4a — the only target has left, so nothing happens.</summary>
    [Fact]
    [Validates("Inspiration", 1)]
    public async Task Inspiration_ATargetWhoConcedesDrawsNothing()
    {
        Stock(3);
        var drawn = _game.Record<CardDrawnEvent>();
        var spell = InHand("Inspiration", Carol);

        await CastOnBobsTurnAsync(spell, Alice);
        _game.Game.Leave(Alice, Majik.Core.Game.LeaveReason.Conceded);
        await _game.ResolveAsync();

        drawn.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 707.10c — a copy of the spell takes its own new target.</summary>
    [Fact]
    [Validates("Inspiration", 1)]
    public async Task Inspiration_ACopyWithANewTargetDrawsForBothTargets()
    {
        Stock(5);
        var inspiration = InHand("Inspiration", Carol);
        var twincast = InHand("Twincast", Carol);

        await CastOnBobsTurnAsync(inspiration, Alice);
        var onStack = _game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        (await _game.CastAsync(Carol, twincast, onStack)).Should().BeTrue();
        _game.Script(Carol).QueueTargets([Bob]);
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(2, 2, 0);
    }

    /// <summary>"Target player draws X cards."</summary>
    [Fact]
    public async Task TheTargetPlayerDrawsTheAnnouncedX()
    {
        Stock(4);
        _game.Script(Carol).QueueX(3);

        await CastOnOwnTurnAsync(Fixture("{X}{U}{U}", "target player", new EffectDef.PlayersDraw(
            new Drawers.Target(0), QuantityDef.AnnouncedX)), Alice);
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(3, 0, 0);
    }

    // ── Target opponent ─────────────────────────────────────────────────

    /// <summary>"Target opponent draws a card."</summary>
    private Card OpponentDraws() => Fixture("{U}", "target opponent",
        new EffectDef.PlayersDraw(new Drawers.Target(0), QuantityDef.Of(1)));

    [Fact]
    public async Task EitherOpponentMayBeTheTarget()
    {
        Stock(3);

        await CastOnBobsTurnAsync(OpponentDraws(), Alice);
        await _game.ResolveAsync();

        Everyone.Select(Held).Should().Equal(1, 0, 0);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TheCasterIsNoOpponent()
    {
        Stock(3);
        var spell = OpponentDraws();
        _game.SetTurn(Carol);

        (await _game.CastAsync(Carol, spell, Carol)).Should().BeFalse();

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    // ── The draw templates ──────────────────────────────────────────────

    /// <summary>The printed target word is asked for, "a card" is read, and X is announced. These three cards stay
    /// uncastable until they have a definition (the new-card rule), so their binding is what is shown here.</summary>
    [Theory]
    [InlineData("Bargain", "target opponent", false)]
    [InlineData("Braingeyser", "target player", true)]
    [InlineData("Prosperity", null, true)]
    public void ATemplateAsksForThePrintedTarget(string name, string? target, bool x)
    {
        var spell = Bind(name);

        spell.Should().NotBeNull();
        spell!.TargetRequests.Select(r => r.Description).Should().Equal(target is null ? [] : [target]);
        spell.HasVariableX.Should().Be(x);
    }

    [Theory]
    [InlineData("Trade Secrets")]
    [InlineData("Nature's Resurgence")]
    public void ATextNotReadWholeIsNotBound(string name) => Bind(name).Should().BeNull();

    private Majik.Core.Game.SpellDefinition? Bind(string name) => OracleSpellBinder.Bind(
        new EmbeddedCardRepository().GetByName(name)!, Carol, o => o, _game.Services.Effects, _game.Services.Stack,
        _game.Services.Replacements, _game.Services.Triggers, _game.Services.EventBus, _game.Services.Zones,
        allowPartial: false);
}
