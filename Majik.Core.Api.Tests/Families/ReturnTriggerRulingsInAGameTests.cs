using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The return-to-hand triggers where the permanent is a commander or a token, the source has left, or nothing can be
/// returned; and what a bot does with them.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("a commander or token returned, a source that left, an offer with nothing to return, and a bot's turn")]
public sealed class ReturnTriggerRulingsInAGameTests
{
    // CR 903.9b: the commander's owner, and nobody else, is asked; a target, a choice and a group alike.
    [Theory]
    [InlineData("Man-o'-War", "UCC", true)]
    [InlineData("Man-o'-War", "UCC", false)]
    [InlineData("Kor Skyfisher", "WC", true)]
    [InlineData("Kor Skyfisher", "WC", false)]
    [InlineData("Kederekt Leviathan", "UUCCCCCC", true)]
    [InlineData("Kederekt Leviathan", "UUCCCCCC", false)]
    public async Task ACommanderReturnedIsItsOwnersToPlace(string name, string mana, bool toCommandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 30).ToArray(), Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, seat, format: GameFormat.Commander, dave: seat);
        var owner = game.Players[^1];
        var commander = (Permanent)game.CommandersOf(owner)[0];
        game.Place(owner, commander);
        game.Services.Effects.Register(ControlEffects.Gain(commander, game.Alice));
        game.Script(game.Alice).OtherTargets = _ => [commander];
        game.Script(game.Alice).QueueFromBattlefield(commander);
        game.Script(owner).QueueYesNo(toCommandZone);

        var source = await Cast(game, name, mana);

        game.Script(owner).YesNoAsked.Should().ContainSingle();
        game.Players.Where(player => player != owner).Should().OnlyContain(player => game.Script(player).YesNoAsked.Count == 0);
        commander.Zone.Should().Be(toCommandZone ? ZoneType.Command : ZoneType.Hand);
        (toCommandZone ? owner.Zones.Command : owner.Zones.Hand).GetCards().Should().Contain(commander);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.10a, 603.3a, 113.7a: the player who last controlled the source controls the trigger; "you control" is that
    // player, and the card goes to its owner.
    [Theory]
    [InlineData("return a creature you control to its owner's hand", false)]
    [InlineData("return another creature you control to its owner's hand", false)]
    [InlineData("return target creature you control to its owner's hand", true)]
    public async Task ADeadStolenSourceReturnsFromWhoeverLastControlledIt(string words, bool targeted)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 2, 2)
            .WithAbility(TriggerProductGame.Frame("When this creature dies", words)).Build(), game.Bob);
        game.Place(game.Bob, (Card)source);
        var (alices, bobs) = (game.Place(game.Alice, "Grizzly Bears"), game.Place(game.Bob, "Hill Giant"));
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        game.SetTurn(game.Alice);
        if (targeted) game.Script(game.Alice).QueueTargets([alices]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        alices.Zone.Should().Be(ZoneType.Hand);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 111.7: tokens leave with the group and cease to exist; lands and the source stay.
    [Fact]
    public async Task AGroupReturnTakesTokensAndLeavesLands()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var token = TokenFactory.CreateCopies((Permanent)bears, game.Bob, 1, game.Services.Zones).Single();
        var land = game.Place(game.Bob, "Forest");
        var mine = game.Place(game.Alice, "Sol Ring");

        var leviathan = await Cast(game, "Kederekt Leviathan", "UUCCCCCC");

        game.Bob.Zones.Hand.GetCards().Should().Equal(bears);
        token.Zone.Should().NotBe(ZoneType.Battlefield);
        mine.Zone.Should().Be(ZoneType.Hand);
        new[] { land, leviathan }.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    // CR 608.2d: an impossible option is not offered.
    [Theory]
    [InlineData("Rescuer Chwinga", "WC")]
    [InlineData("Loyal Gryff", "WCC")]
    [InlineData("Tazeem Raptor", "WCC")]
    public async Task YouMayReturnIsNotAskedWithNothingToReturn(string name, string mana)
    {
        using var game = new TestGame();

        var card = await Cast(game, name, mana);

        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 400.7, 608.2d: the source is gone as the ability resolves, so there is nothing to ask.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task YouMayReturnThisIsAskedOnlyWhileItIsThere(bool gone)
    {
        using var game = new TestGame();
        var onna = (Permanent)game.Place(game.Alice, "Haru-Onna");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WCC");
        game.Script(game.Alice).QueueYesNo(true);
        var removed = false;
        if (gone)
            game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.PreCombatMain, _ =>
            {
                game.Leave(onna, ZoneType.Graveyard);
                removed = true;
                return PriorityAction.Pass;
            });

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Nikko-Onna", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        removed.Should().Be(gone);
        onna.Zone.Should().Be(gone ? ZoneType.Graveyard : ZoneType.Hand);
        game.Script(game.Alice).YesNoAsked.Where(q => q.Contains("Haru-Onna", StringComparison.Ordinal)).Should().HaveCount(gone ? 0 : 1);
    }

    // CR 115.1d, 608.2d: "up to" your own is none for a bot, targeted or chosen.
    [Theory]
    [InlineData("Exosuit Savior")]
    [InlineData("Stickytongue Sentinel")]
    [InlineData("Flock Impostor")]
    [InlineData("Shimmerwing Chimera")]
    [InlineData("Kazandu Stomper")]
    [InlineData("Disruptor of Currents")]
    [InlineData("Spider-Byte, Web Warden")]
    public async Task ABotReturnsNoneOfItsOwnWhereItMayReturnNone(string name)
    {
        foreach (var heuristic in new[] { false, true })
        {
            using var game = new TestGame();
            game.SetAgent(game.Alice, heuristic ? new Majik.Core.Players.Agents.HeuristicBotAgent()
                : new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7)));
            Card[] mine = [game.Place(game.Alice, "Grizzly Bears"), game.Place(game.Alice, "Forest"), game.Place(game.Alice, "Forest"),
                game.Place(game.Alice, "Glorious Anthem")];
            game.SetTurn(game.Alice);
            var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
            game.Enter(game.Alice, (Permanent)card);
            await game.ResolveAsync();
            if (name == "Shimmerwing Chimera") await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.Upkeep);
            await game.ResolveAsync();

            mine.Should().OnlyContain(held => held.Zone == ZoneType.Battlefield, $"heuristic {heuristic}");
            card.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    // CR 115.1: a mandatory target is taken from the bot's own side when no opponent has one, so the cast waits.
    [Theory]
    [InlineData("Man-o'-War", null, null, false)]
    [InlineData("Man-o'-War", "Grizzly Bears", null, false)]
    [InlineData("Man-o'-War", "Grizzly Bears", "Slippery Bogle", false)]
    [InlineData("Man-o'-War", "Grizzly Bears", "Hill Giant", true)]
    [InlineData("Man-o'-War", null, "Hill Giant", true)]
    [InlineData("Stern Proctor", null, null, true)]
    [InlineData("Stern Proctor", "Sol Ring", null, false)]
    [InlineData("Stern Proctor", "Sol Ring", "Sol Ring", true)]
    [InlineData("Exclusion Mage", "Grizzly Bears", null, true)]
    [InlineData("Vedalken Aethermage", "Grizzly Bears", null, true)]
    [InlineData("Whitemane Lion", null, "Hill Giant", false)]
    [InlineData("Whitemane Lion", "Grizzly Bears", null, true)]
    [InlineData("Invasive Species", null, null, true)]
    [InlineData("Rescuer Chwinga", null, null, true)]
    public void ABotCastsWhatWouldNotTakeOnlyItsOwn(string name, string? mine, string? theirs, bool casts)
    {
        using var game = new TestGame();
        if (mine is not null) game.Place(game.Alice, mine);
        if (theirs is not null) game.Place(game.Bob, theirs);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        using (game.Game.EnterScope())
            EntryReturnPolicy.WorthCasting(card, game.Alice, game.Context(game.Alice)).Should().Be(casts);
    }

    // A bot's whole turn ends: no free spell comes back to be cast again for ever.
    [Theory]
    [InlineData(true, "Tidespout Tyrant", "Memnite", "Ornithopter", "Memnite")]
    [InlineData(false, "Tidespout Tyrant", "Memnite", "Ornithopter", "Memnite")]
    [InlineData(true, "Kor Skyfisher", "Whitemane Lion", "Man-o'-War", "Shrieking Drake")]
    [InlineData(false, "Kor Skyfisher", "Whitemane Lion", "Man-o'-War", "Shrieking Drake")]
    public async Task ABotsTurnEnds(bool heuristic, string inPlay, params string[] hand)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, heuristic ? new Majik.Core.Players.Agents.HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7)));
        game.Place(game.Alice, inPlay);
        foreach (var land in new[] { "Plains", "Plains", "Island", "Island", "Island" }) game.Place(game.Alice, land);
        foreach (var name in hand) game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var player in game.Players)
            for (var i = 0; i < 5; i++) game.Place(player, "Forest", ZoneType.Library);
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(game.Alice);

        casts.Count.Should().BeInRange(1, 10);
        game.Players.Should().OnlyContain(player => !player.HasLost);
    }

    private static async Task<Permanent> Cast(TestGame game, string name, string mana)
    {
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();
        return card;
    }
}
