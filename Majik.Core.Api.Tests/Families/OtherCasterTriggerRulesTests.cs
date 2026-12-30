using System.Collections.Immutable;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays cast and trigger behavior in real games")]
public sealed class OtherCasterTriggerRulesTests
{
    private const string Sam = "Sam Kirk, Xenoanthropologist";
    private const string OpposingCreature = "Whenever an opponent casts a creature spell";
    private const string AnyCreature = "Whenever a player casts a creature spell";
    private const string Hurt = "this creature deals 1 damage to that player";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SamKirkInvestigatesOnceWhenAnOpponentCastsACreatureThatIsCountered(int seats, bool doubled)
    {
        using var game = seats == 2 ? new TestGame() : FourSeats();
        game.Place(game.Alice, Sam);
        if (doubled) game.Place(game.Alice, "Parallel Lives");
        var actions = game.Record<KeywordActionEvent>();
        game.SetTurn(game.Bob);
        var bear = await Cast(game, game.Bob, "Grizzly Bears");
        var counter = (Card)game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        (await game.CastAsync(game.Alice, counter, game.Services.Stack.GetAll().OfType<StackSpell>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
        actions.Should().ContainSingle(e => e.Action == KeywordActionFamilies.Investigate && e.Player == game.Alice);
        game.Players.SelectMany(p => p.Zones.Battlefield.CardsView.Where(c => c.HasSubtype(CardSubtype.Clue))
            .Select(_ => p)).Should().Equal(Enumerable.Repeat(game.Alice, doubled ? 2 : 1));
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public async Task EachOpponentCountsButTheControllerAndTeammatesDoNot(bool teams, int count)
    {
        using var game = FourSeats(teams);
        Listener(game, game.Alice, OpposingCreature, "you gain 1 life");
        foreach (var seat in game.Players)
        {
            game.SetTurn(seat);
            await Cast(game, seat, "Grizzly Bears");
            await game.ResolveAsync();
        }

        game.Alice.LifeTotal.Should().Be(20 + count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheOpponentsInstantOrSorceryCanDrawForTheController(int seats)
    {
        using var game = seats == 2 ? new TestGame() : FourSeats();
        Listener(game, game.Alice, "Whenever an opponent casts an instant or sorcery spell", "draw a card");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.SetTurn(game.Bob);
        var instant = CastSpells.Kinds["an instant"].Match;
        var sorcery = CastSpells.Kinds["an instant or sorcery"].Match;
        await CastSpells.Cast(game, game.Bob, CastSpells.Hold(game, game.Bob, instant));
        await CastSpells.Cast(game, game.Bob, CastSpells.Hold(game, game.Bob, sorcery));
        await CastSpells.Cast(game, game.Alice, CastSpells.Hold(game, game.Alice, instant));
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Select(c => c.Name).Should().BeEquivalentTo(new[] { "Forest", "Island" });
        game.Bob.Zones.Hand.CardsView.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KambalDrainsOnlyAnOpposingNoncreatureCasterWhileOnTheBattlefield(int seats)
    {
        using var game = seats == 2 ? new TestGame() : FourSeats();
        var kambal = (Creature)game.Place(game.Alice, "Kambal, Consul of Allocation", ZoneType.Hand);
        kambal.ManaCost.Should().Be("{1}{W}{B}");
        kambal.Supertypes.Should().Contain(CardSupertype.Legendary);
        kambal.HasSubtype(CardSubtype.Human).Should().BeTrue();
        kambal.HasSubtype(CardSubtype.Advisor).Should().BeTrue();
        kambal.BasePower.Should().Be(2);
        kambal.BaseToughness.Should().Be(3);
        kambal.Owner.Should().BeSameAs(game.Alice);
        kambal.Controller.Should().BeSameAs(game.Alice);
        var trigger = kambal.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which;
        trigger.ActiveZones.Should().Equal(ZoneType.Battlefield);

        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Sol Ring");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(20);

        game.SetTurn(game.Alice);
        await CastSpells.Cast(game, game.Alice, kambal);
        await game.ResolveAsync();
        await Cast(game, game.Alice, "Sol Ring");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.LifeLostThisTurn.Should().Be(0);

        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Ornithopter");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(20);
        await Cast(game, game.Bob, "Mind Stone");
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(18);
        game.Bob.LifeLostThisTurn.Should().Be(2);
        game.Alice.LifeTotal.Should().Be(22);
        game.Players.Skip(2).Should().OnlyContain(seat => seat.LifeTotal == 20);
    }

    [Fact]
    public async Task CindervinesDamageReachesOnlyTheOpposingCaster()
    {
        using var game = FourSeats(teams: true);
        game.Place(game.Alice, "Cindervines");
        foreach (var seat in game.Players)
        {
            game.SetTurn(seat);
            await Cast(game, seat, "Sol Ring");
            await game.ResolveAsync();
        }

        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 20, 19, 19);
    }

    [Fact]
    public async Task ArtifactCreatureMatchesBothKindsAndDoesNotMatchNoncreature()
    {
        using var game = FourSeats();
        Listener(game, game.Alice, AnyCreature, "you gain 1 life");
        Listener(game, game.Bob, "Whenever a player casts an artifact spell", "you gain 1 life");
        Listener(game, game.Carol, "Whenever a player casts a noncreature spell", "you gain 1 life");
        foreach (var seat in new[] { game.Alice, game.Players.Last() })
        {
            game.SetTurn(seat);
            await Cast(game, seat, "Ornithopter");
            await game.ResolveAsync();
        }
        game.Alice.LifeTotal.Should().Be(22);
        game.Bob.LifeTotal.Should().Be(22);
        game.Carol.LifeTotal.Should().Be(20);

        game.SetTurn(game.Players.Last());
        await Cast(game, game.Players.Last(), "Sol Ring");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
        game.Bob.LifeTotal.Should().Be(23);
        game.Carol.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task CopyingACreatureSpellDoesNotMakeAnotherCast()
    {
        using var game = FourSeats();
        Listener(game, game.Alice, OpposingCreature, "you gain 1 life");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.GetAll().OfType<StackSpell>().Single(), game.Bob);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Bob.Zones.Battlefield.CardsView.Should().HaveCount(2);
    }

    [Fact]
    public async Task TheNextCastUsesTheNewControllerAndTheWaitingTriggerSurvivesSourceLoss()
    {
        using var game = FourSeats();
        var sam = (Permanent)game.Place(game.Alice, Sam);
        var actions = game.Record<KeywordActionEvent>();
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);

        sam.ChangeController(game.Bob);
        await CastSpells.Cast(game, game.Alice, CastSpells.Hold(game, game.Alice, CastSpells.Kinds["a creature"].Match));
        await CastSpells.Cast(game, game.Bob, CastSpells.Hold(game, game.Bob, CastSpells.Kinds["a creature"].Match));
        game.Leave(sam, ZoneType.Exile);
        await game.ResolveAsync();

        actions.Where(e => e.Action == KeywordActionFamilies.Investigate).Select(e => e.Player)
            .Should().Equal(game.Bob, game.Alice);
    }

    [Fact]
    public async Task AFaceDownSpellMatchesCreatureAndColorlessWithoutExposingItsTrueTraits()
    {
        using var game = FourSeats();
        Listener(game, game.Alice, OpposingCreature, "you gain 1 life");
        Listener(game, game.Bob, "Whenever a player casts a red spell", "you gain 1 life");
        Listener(game, game.Carol, "Whenever a player casts a colorless spell", "you gain 1 life");
        Listener(game, game.Players.Last(), "Whenever a player casts a Wizard spell", "you gain 1 life");
        game.SetTurn(game.Players.Last());
        const string hidden = "Fixture Secret Lurker";
        var fixture = CardDefinition.Creature(hidden, "{R}{R}", 4, 3).WithSubtype(CardSubtype.Wizard)
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{3}{R}")));
        var morph = (Card)game.Place(game.Players.Last(), (Card)DefinitionBuild.Build(fixture.Build(), game.Players.Last()), ZoneType.Hand);
        var alternative = CastOptions.Candidates(game.Players.Last(), game.Context(game.Players.Last()))
            .Single(o => ReferenceEquals(o.Card, morph) && o.Alternative is FaceDownCastCost).Alternative;
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(game.Players.Last(), "3");
        (await game.ActAsync(game.Players.Last(), new PriorityAction.CastSpell(morph, [], AlternativeCost: alternative))).Should().BeTrue();
        EventPayloadBuilder.Build(casts.Single(), game.Alice).GetRawText().Should().NotContain(hidden);
        await game.ResolveAsync();

        game.Players.Select(p => p.LifeTotal).Should().Equal(21, 20, 21, 20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForkAndNestedForkKeepTheCasterAndTheFiring(bool stacked)
    {
        using var game = FourSeats();
        Listener(game, game.Alice, AnyCreature, Hurt);
        game.SetTurn(game.Carol);
        await Cast(game, game.Carol, "Grizzly Bears");
        if (stacked)
            using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Carol);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        nested.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19, 20);
        fork.State.Players[2].LifeTotal.Should().Be(20);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        fork.State.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19, 20);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AnOpponentsConcessionDoesNotRetargetTheTrigger()
    {
        using var game = FourSeats();
        Listener(game, game.Alice, OpposingCreature, Hurt);
        game.SetTurn(game.Alice);
        await CastSpells.Cast(game, game.Bob, CastSpells.Hold(game, game.Bob, CastSpells.Kinds["a creature"].Match));
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        game.Services.Stack.Count.Should().Be(0);
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Players.Should().OnlyContain(seat => seat.LifeTotal == 20);
    }

    [Fact]
    public async Task ThatPlayerDrawsForTheCasterEvenDuringSomeoneElsesTurn()
    {
        using var game = FourSeats();
        Listener(game, game.Alice, OpposingCreature, "that player draws a card");
        foreach (var seat in game.Players) game.Place(seat, "Island", ZoneType.Library);
        game.SetTurn(game.Carol);
        await Cast(game, game.Bob, "Spectral Sailor");
        await game.ResolveAsync();

        game.Players.Select(seat => seat.Zones.Hand.Count).Should().Equal(0, 1, 0, 0);
    }

    [Theory]
    [InlineData("its controller draws a card")]
    public void UnprovedOperandsStayUnread(string instruction)
    {
        var frame = TriggerProductGame.TryFrame(OpposingCreature, instruction);
        (frame is null || !TriggerProductGame.Allowed(frame)).Should().BeTrue();
    }

    // CR 701.6a, 707.10: only an event that is a spell being cast gives "that spell" to counter; a draw, a death and
    // "cast or copy", whose spell may never have been cast, don't.
    [Theory]
    [InlineData("Whenever an opponent draws a card")]
    [InlineData("Whenever a creature dies")]
    [InlineData("Whenever you cast or copy an instant or sorcery spell")]
    public void CounteringStaysUnreadWhereTheEventCastsNoSpell(string head)
    {
        TriggerProductGame.Allowed(head, "you gain 1 life").Should().BeTrue("the event itself is read");
        TriggerProductGame.Allowed(head, "counter that spell").Should().BeFalse();
    }

    [Fact]
    public async Task TwoControllersStackInTurnOrderAndReplayFromThatPoint()
    {
        var table = Position();
        using var facade = table.Facade;
        var bear = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        GameSnapshot? waiting = null;
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (waiting is null && facade.LiveStack.Count == 3)
            {
                facade.LiveStack.GetAll().OfType<TriggeredAbility>().Select(a => a.Controller)
                    .Should().Equal(table.Alice, table.Bob);
                waiting = facade.SaveSnapshot();
            }
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(bear.InstanceId) != true) return null;
            cast = true;
            return LiveTable.Cast(bear);
        });

        table.Problems.Should().BeEmpty();
        waiting.Should().NotBeNull();
        var hydra = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Managorger Hydra");
        hydra.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        table.Bob.Zones.Battlefield.CardsView.Should().ContainSingle(c => c.HasSubtype(CardSubtype.Clue));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(waiting))!,
            () => Position().Facade, g => g.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        replay.LiveStack.GetAll().OfType<TriggeredAbility>().Select(a => a.Controller)
            .Should().Equal(replay.Alice, replay.Bob);

        // Each stack object needs at most one pass per player before resolving (CR 117.4).
        for (var pass = 0; pass < 3 * replay.Seats.Count; pass++)
        {
            var priority = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = priority.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        replay.LiveStack.IsEmpty.Should().BeTrue();
        replay.Bob.Zones.Battlefield.CardsView.Should().ContainSingle(c => c.HasSubtype(CardSubtype.Clue));

        static LiveTable Position()
        {
            var alice = new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Managorger Hydra", "Forest", "Forest"]);
            var table = LiveTable.Create(alice, new Seat(Battlefield: [Sam]), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public async Task ASeriesOfCastsResolvesOneFiringPerMatchingListener(int listeners)
    {
        using var game = FourSeats();
        var registered = game.Services.Triggers.RegisteredCount;
        game.Place(game.Alice, Sam, ZoneType.Hand);
        for (var i = 0; i < listeners; i++)
            Listener(game, game.Alice, OpposingCreature, "you gain 1 life");
        game.Services.Triggers.RegisteredCount.Should().Be(registered + listeners);
        game.SetTurn(game.Bob);
        var bear = CastSpells.Kinds["a creature"].Match;
        for (var i = 0; i < 100; i++)
        {
            await CastSpells.Cast(game, game.Bob, CastSpells.Hold(game, game.Bob, bear));
            await game.ResolveAsync();
        }

        game.Alice.LifeTotal.Should().Be(20 + 100 * listeners);
    }

    [Fact]
    public async Task BotSeatsPassPriorityAndResolveInvestigate()
    {
        using var game = FourSeats();
        game.Place(game.Alice, Sam);
        foreach (var player in game.Players)
            game.SetAgent(player, BotSeat.Create(player, "boros-energy", seed: 1));
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Ornithopter");

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle(c => c.HasSubtype(CardSubtype.Clue));
    }

    private static TestGame FourSeats(bool teams = false) => new(carol: new(), dave: new(), seatTeams: teams
        ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1) : null);

    private static Permanent Listener(TestGame game, Player owner, string head, string instruction)
    {
        var fixture = CardDefinition.Creature("Fixture Listener", "", 2, 8)
            .WithAbility(TriggerProductGame.Frame(head, instruction));
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(fixture.Build(), owner));
    }

    private static async Task<Card> Cast(TestGame game, Player player, string name)
    {
        var card = (Card)game.Place(player, name, ZoneType.Hand);
        await CastSpells.Cast(game, player, card);
        return card;
    }
}
