using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("Plays the spell's alternate layouts and the triggers of the creatures that helped cast it.")]
public sealed class TeamworkInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Atlantis Attacks")]
    [InlineData("Cruel Alliance")]
    [InlineData("Go Nuts!")]
    [InlineData("Timeline Inquiry")]
    [Validates("Atlantis Attacks", 1)]
    [Validates("Atlantis Attacks", 2, 1, 2)]
    [Validates("Cruel Alliance", 1)]
    [Validates("Cruel Alliance", 2)]
    [Validates("Go Nuts!", 1)]
    [Validates("Go Nuts!", 2, 1, 2)]
    [Validates("Timeline Inquiry", 1)]
    [Validates("Timeline Inquiry", 2)]
    public async Task TeamworkChangesTheAnnouncedSpell(string card)
    {
        foreach (var seats in new[] { 2, 4 }) await Play(card, seats);
    }

    internal static async Task Play(string name, int seats, bool playersGame = false, Variant variant = Variant.Plain,
        bool countered = false, bool restInPeace = false, CardDefinition? fixture = null)
    {
        if (name == "Atlantis Attacks")
        {
            await Atlantis(seats, playersGame);
            return;
        }
        foreach (var paid in new[] { false, true })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = playersGame ? new TestGame(playersGame: true) : Table.New(variant, atLeast: seats);
            if (playersGame) Table.Count();
            var table = Table.Of(game);
            var you = variant == Variant.Copy ? table.Owner : table.You;
            var receiver = table.You;
            var foe = game.Players.First(player => player != you);
            game.SetTurn(you);
            var teammate = (Permanent)game.Place(you, name == "Go Nuts!" ? "Hill Giant" : "Grizzly Bears");
            teammate.HasSummoningSickness = true;
            var from = table.Owner == you ? ZoneType.Hand : ZoneType.Exile;
            var card = fixture is null ? game.Place(table.Owner, name, from)
                : (Card)game.Place(table.Owner, DefinitionBuild.Build(fixture, table.Owner), from);
            if (from == ZoneType.Exile) ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);
            var life = receiver.LifeTotal;
            var taps = game.Record<PermanentTappedEvent>();
            var announcingPaid = paid || countered;

            async Task PlayCast(string mana, Action? prepareResolution = null)
            {
                if (countered)
                {
                    game.AddMana(you, mana);
                    await Cast(game, you, card, paid: true);
                    using (game.Game.EnterScope())
                        Fx.Counter(game.Services.Stack, Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top));
                    game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, you);
                    teammate.Untap();
                    taps.Clear();
                    announcingPaid = paid;
                }
                game.AddMana(you, mana);
                await Cast(game, you, card, paid);
                if (variant == Variant.Copy)
                {
                    using var scope = game.Game.EnterScope();
                    var original = Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top);
                    SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, receiver);
                    Fx.Counter(game.Services.Stack, original);
                }
                prepareResolution?.Invoke();
                if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
                await game.ResolveAsync();
            }

            if (name == "Cruel Alliance")
            {
                var small = game.Place(foe, "Walking Corpse");
                var large = game.Place(foe, "Rumbling Baloth");
                game.Script(you).OtherTargets = request =>
                {
                    Assert.Contains(small, request.LegalCandidates);
                    Assert.Equal(announcingPaid, request.LegalCandidates.Contains(large));
                    return [announcingPaid ? large : small];
                };
                await PlayCast("2B");
                Assert.Equal(paid ? ZoneType.Battlefield : ZoneType.Exile, small.Zone);
                Assert.Equal(paid ? ZoneType.Exile : ZoneType.Battlefield, large.Zone);
                Assert.Equal(life + (paid ? 3 : 0), receiver.LifeTotal);
            }
            else if (name == "Go Nuts!")
            {
                var opponent = game.Place(foe, "Hill Giant");
                if (paid) game.Script(you).QueueModes([0, 1]);
                else game.Script(you).QueueMode(0);
                game.Script(you).OtherTargets = request => [request.LegalCandidates.Contains(teammate) ? teammate : opponent];
                await PlayCast("G");
                Assert.Equal(4, teammate.GetEffectivePower());
                Assert.Equal(ZoneType.Battlefield, teammate.Zone);
                Assert.Equal(paid ? ZoneType.Graveyard : ZoneType.Battlefield, opponent.Zone);
            }
            else
            {
                var draws = game.Record<CardDrawnEvent>();
                var discard = game.Place(receiver, "Forest", ZoneType.Hand);
                for (var i = 0; i < 3; i++) game.Place(receiver, "Island", ZoneType.Library);
                await PlayCast("3U", () => game.Script(receiver).QueueChoice(choices =>
                    [Assert.Single(choices, choice => ReferenceEquals(choice, discard))]));
                Assert.Equal(3, draws.Count);
                Assert.Equal(paid ? ZoneType.Hand : restInPeace ? ZoneType.Exile : ZoneType.Graveyard, discard.Zone);
            }

            Assert.True(teammate.HasSummoningSickness);
            Assert.Equal(paid, teammate.IsTapped);
            if (paid) Assert.Same(teammate, Assert.Single(taps).Permanent);
            else Assert.Empty(taps);
        }
    }

    private static async Task Atlantis(int seats, bool playersGame)
    {
        foreach (var both in new[] { false, true })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(playersGame: playersGame);
            Table.Count();
            var you = game.Alice;
            var foe = game.Players[^1];
            game.SetTurn(you);
            var card = game.Place(you, "Atlantis Attacks", ZoneType.Hand);
            var helpers = new[] { game.Place(you, "Grizzly Bears"), game.Place(you, "Walking Corpse") };
            var toReturn = new[] { game.Place(foe, "Wind Drake"), game.Place(foe, "Sol Ring") };
            var land = game.Place(foe, "Island");
            if (!both) game.Script(you).QueueMode(0);
            game.Script(you).OtherTargets = request =>
            {
                if (request.LegalCandidates.Contains(you))
                {
                    Assert.Equal(game.Players.Count, request.LegalCandidates.Count);
                    return [you];
                }
                Assert.DoesNotContain(land, request.LegalCandidates);
                Assert.Equal(1, request.MinTargets);
                Assert.Equal(2, request.MaxTargets);
                return toReturn;
            };
            game.AddMana(you, "5UU");
            await Cast(game, you, card, paid: both);
            if (both) game.Services.Zones.MoveCard(toReturn[0], ZoneType.Battlefield, ZoneType.Graveyard, foe);
            await game.ResolveAsync();

            Assert.All(helpers, helper => Assert.Equal(both, ((Permanent)helper).IsTapped));
            Assert.Equal(both ? ZoneType.Graveyard : ZoneType.Battlefield, toReturn[0].Zone);
            Assert.Equal(both ? ZoneType.Hand : ZoneType.Battlefield, toReturn[1].Zone);
            Assert.Equal(ZoneType.Battlefield, land.Zone);
            var token = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), permanent => permanent.IsToken);
            Assert.Same(you, token.Owner);
            Assert.Equal((6, 5), token.PrintedPowerToughness);
            Assert.Contains(CardSubtype.Leviathan, token.Subtypes);
            Assert.True(token.HasEffectiveKeyword("Hexproof"));
        }
    }

    internal static bool RecognizesWatcher(TriggeredAbilityDef? ability) => ability?.When is
        TriggerDef.BecomesTapped { PaidPrice: OptionalPriceKind.Teamwork }
        or TriggerDef.SpellCast { PaidPrice: OptionalPriceKind.Teamwork };

    internal static Task PlayWatcherReading(TestGame game, bool watchesTap, TriggeredAbilityDef? frame)
    {
        var builder = CardDefinition.Creature("Teamwork Watcher", "{1}", 2, 2);
        if (frame is not null) builder.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice));
        return PlayWatcher(game, game.Alice, source, watchesTap);
    }

    internal static async Task PlayWatcher(TestGame game, Player you, Permanent source, bool watchesTap)
    {
        game.SetTurn(you);
        var power = source.GetEffectivePower();
        var draws = game.Record<CardDrawnEvent>();
        source.Tap();
        await game.ResolveAsync();
        Assert.Equal(power, source.GetEffectivePower());
        Assert.Empty(draws);
        source.Untap();

        var plain = game.Place(you, "Timeline Inquiry", ZoneType.Hand);
        var discard = game.Place(you, "Forest", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(you, "Island", ZoneType.Library);
        game.AddMana(you, "3U");
        await Cast(game, you, plain, paid: false);
        game.Script(you).QueueChoice(choices => [Assert.Single(choices, choice => choice == discard)]);
        await game.ResolveAsync();
        Assert.Equal(3, draws.Count(draw => draw.Player == you));
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card != source);
        Assert.Equal(power, source.GetEffectivePower());
        draws.Clear();

        var helper = watchesTap ? source : (Permanent)game.Place(you, "Grizzly Bears");
        var spell = game.Place(you, "Timeline Inquiry", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Island", ZoneType.Library);
        game.AddMana(you, "3U");
        game.Script(you).QueueChoice(choices => [Assert.Single(choices, choice => choice == helper)]);
        await Cast(game, you, spell, paid: true);
        await game.ResolveAsync();

        Assert.Equal(power + (watchesTap ? 1 : 0), source.GetEffectivePower());
        Assert.Equal(watchesTap ? 4 : 3, draws.Count(draw => draw.Player == you));
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card != source);
        if (watchesTap) Assert.Empty(tokens);
        else AssertRobot(Assert.Single(tokens));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Agent Maria Hill", 1)]
    [Validates("Virtual Assistant", 2)]
    public async Task WatchersFollowTheActualTapAndCast(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var maria = (Permanent)game.Place(you, "Agent Maria Hill");
        var assistant = (Permanent)game.Place(you, "Virtual Assistant");
        Assert.True(assistant.HasEffectiveKeyword("Defender"));
        for (var i = 0; i < 7; i++) game.Place(you, "Island", ZoneType.Library);
        var draws = game.Record<CardDrawnEvent>();
        maria.Tap();
        await game.ResolveAsync();
        Assert.Empty(draws);
        Assert.Equal(2, maria.GetEffectivePower());
        maria.Untap();

        var spell = game.Place(you, "Timeline Inquiry", ZoneType.Hand);
        game.AddMana(you, "3U");
        game.Script(you).QueueChoice(choices => [Assert.Single(choices, choice => ReferenceEquals(choice, maria))]);
        var casts = game.Record<SpellCastEvent>();
        await Cast(game, you, spell, paid: true);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, Assert.Single(casts).Spell, you);
        await game.ResolveAsync();

        Assert.Single(casts);
        Assert.True(maria.IsTapped);
        Assert.False(assistant.IsTapped);
        Assert.Equal(3, maria.GetEffectivePower());
        Assert.Equal(2, maria.GetEffectiveToughness());
        Assert.Equal(7, draws.Count);
        Assert.Equal(7, you.Zones.Hand.GetCards().Count());
        AssertRobot(Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), permanent => permanent.IsToken));
    }

    private static void AssertRobot(Permanent robot)
    {
        Assert.Contains(CardSubtype.Robot, robot.Subtypes);
        Assert.Contains(CardSubtype.Hero, robot.Subtypes);
        Assert.True(CurrentCharacteristics.HasType(robot, CardType.Artifact));
        Assert.True(robot.HasEffectiveKeyword("Flying"));
        Assert.Equal((1, 1), robot.PrintedPowerToughness);
    }

    [Fact]
    [ExpectsContainedFault] // The scripted negative-power selection is deliberately refused.
    public async Task ModesAndManaMustLeaveAPayableSignedPowerTotal()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Go Nuts!", ZoneType.Hand);
        var elf = (Permanent)game.Place(you, "Llanowar Elves");
        elf.ClearSummoningSickness();
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var negative = (Permanent)game.Place(you, "Ornithopter");
        negative.SetPrintedPowerToughness(-1, 2);
        var forest = game.Place(you, "Forest");
        Assert.Equal(CastOptions.NormalId, Assert.Single(Offers(game, you, card)).Id);

        var foe = game.Place(game.Bob, "Grizzly Bears");
        ((Permanent)forest).Tap();
        Assert.Equal(CastOptions.NormalId, Assert.Single(Offers(game, you, card)).Id);
        ((Permanent)forest).Untap();
        Assert.Contains(Offers(game, you, card), way => way.Id == "normal-teamwork");
        game.Script(you).QueueManaFrom(forest);
        game.Script(you).OtherTargets = request => [request.LegalCandidates.Contains(bear) ? bear : foe];
        game.Script(you).QueueChoice(choices =>
        {
            Assert.Contains(negative, choices);
            return [elf, bear, negative];
        });
        game.Script(you).QueueChoice(_ => [elf, bear]);
        await Cast(game, you, card, paid: true);
        await game.ResolveAsync();
        Assert.True(elf.IsTapped);
        Assert.True(bear.IsTapped);
        Assert.False(negative.IsTapped);
        Assert.Equal(ZoneType.Graveyard, foe.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsTapForBetterRemovalWhenTheyCanKeepABlocker(bool shipped, bool teamwork)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var seat = new TestSeat(Deck: ["Swamp", "Swamp", "Swamp", "Swamp"]);
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, 194, dave: extra, playersGame: true);
            var you = game.Alice;
            var card = game.Place(you, "Cruel Alliance", ZoneType.Hand);
            var material = (Permanent)game.Place(you, "Grizzly Bears");
            if (teamwork) game.Place(you, "Wall of Stone");
            var target = game.Place(game.Players[^1], teamwork ? "Rumbling Baloth" : "Grizzly Bears");
            IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 194, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(you, bot);
            game.SetTurn(you);
            for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
            var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(card, cast.Card);
            Assert.True(await game.ActAsync(you, cast));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, target.Zone);
            Assert.Equal(teamwork, material.IsTapped);
        }
    }

    private static async Task Cast(TestGame game, Player caster, Card card, bool paid)
    {
        var plain = card.Zone == ZoneType.Exile ? CastOptions.FromExileId : CastOptions.NormalId;
        var id = paid ? plain + "-teamwork" : plain;
        var cast = Assert.Single(Offers(game, caster, card), way => way.Id == id);
        Assert.True(await game.ActAsync(caster, OptionalCastPriceInAGameTests.Action(cast)));
    }

    private static IEnumerable<CastOption> Offers(TestGame game, Player caster, Card card)
    {
        var context = game.Context(caster);
        var offer = new OfferDryRun(context, game.Services.Effects);
        return CastOptions.Candidates(caster, context, only: card).Select(offer.Offer).OfType<CastOption>();
    }
}
