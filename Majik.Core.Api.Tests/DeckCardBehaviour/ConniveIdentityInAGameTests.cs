using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[WholeCards.OwnCardRows("Resolve pending abilities across changes of control, departures, returns and game forks.")]
public sealed class ConniveIdentityInAGameTests
{
    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 12).ToArray());
        return new TestGame(seat, seat, seats >= 3 ? seat : null, dave: seats >= 4 ? seat : null, playersGame: true);
    }

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets), name);
    }

    private static async Task SecondSpell(TestGame game)
    {
        await Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();
        await Cast(game, game.Bob, "Fog", "G");
        await StackTriggers(game);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OnlyThePermanentThatTriggeredCanReceiveTheCounter(int seats, bool blink)
    {
        using var game = Table(seats);
        var shredder = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        var original = shredder.Ref;
        var discard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);
        var events = game.Record<KeywordActionEvent>();

        await SecondSpell(game);
        if (blink) await Cast(game, game.Alice, "Cloudshift", "W", shredder);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, shredder.Zone);
        Assert.Equal(blink, original != shredder.Ref);
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
        Assert.Equal("Wastes", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
        Assert.Equal(blink ? 0 : 1, shredder.Counters.Count(CounterType.PlusOnePlusOne));
        var action = Assert.Single(events, e => e.Action == KeywordActionFamilies.Connive);
        Assert.Same(game.Alice, action.Player);
        Assert.Equal(1, action.Amount);
        Assert.Equal(original, action.Subject);
    }

    private static async Task StackTriggers(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

    private static async Task ResolveTop(TestGame game) =>
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

    private static async Task Steal(TestGame game, Permanent subject, Player thief)
    {
        var keiga = game.Place(thief, "Keiga, the Tide Star");
        game.Script(thief).QueueTargets([subject]);
        game.Script(thief).QueueYesNo(true);
        await Cast(game, game.Alice, "Murder", "1BB", keiga);
        await ResolveTop(game);
        await StackTriggers(game);
        await ResolveTop(game);
        Assert.Same(thief, subject.Controller);
    }

    [Theory]
    [InlineData("Merfolk Branchwalker", false, 2)]
    [InlineData("Merfolk Branchwalker", true, 2)]
    [InlineData("Cenote Scout", true, 2)]
    [InlineData("Seekers' Squire", true, 2)]
    [InlineData("Grizzly Bears", true, 2)]
    [InlineData("Cenote Scout", false, 3)]
    [InlineData("Seekers' Squire", false, 4)]
    public async Task TheCurrentOrLastControllerExplores(string name, bool dies, int seats)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]),
            new TestSeat(Deck: ["Mountain", "Mountain"]), seats >= 3 ? new TestSeat() : null,
            dave: seats >= 4 ? new TestSeat() : null, playersGame: true);
        if (name == "Grizzly Bears") game.Place(game.Alice, "Path of Discovery");
        var explorer = (Permanent)await game.EnterAsync(game.Alice, name);
        var original = explorer.Ref;
        var events = game.Record<CreatureExploredEvent>();
        await StackTriggers(game);
        await Steal(game, explorer, game.Bob);
        if (dies)
        {
            await Cast(game, game.Alice, "Murder", "1BB", explorer);
            await ResolveTop(game);
            Assert.Equal(ZoneType.Graveyard, explorer.Zone);
        }
        await game.ResolveAsync();

        Assert.Equal("Mountain", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        var action = Assert.Single(events);
        Assert.Same(game.Bob, action.Controller);
        Assert.Equal(original, action.ExploredObject);
    }

    [Theory]
    [InlineData("Heartfire Hero", false, 1)]
    [InlineData("Heartfire Hero", true, 0)]
    [InlineData("Kavu Predator", false, 3)]
    [InlineData("Kavu Predator", true, 0)]
    [InlineData("Hired Claw", false, 1)]
    [InlineData("Hired Claw", true, 0)]
    [InlineData("Joraga Treespeaker", false, 1)]
    [InlineData("Joraga Treespeaker", true, 0)]
    public async Task AnAbilityCanOnlyPutCountersOnTheOriginalCreature(string name, bool blink, int counters)
    {
        using var game = Table(2);
        var subject = (Permanent)game.Place(game.Alice, name);
        var original = subject.Ref;
        if (name == "Heartfire Hero")
        {
            await Cast(game, game.Alice, "Giant Growth", "G", subject);
            await StackTriggers(game);
        }
        else if (name == "Kavu Predator")
        {
            await Cast(game, game.Bob, "Revitalize", "2W");
            await ResolveTop(game);
            await StackTriggers(game);
        }
        else
        {
            if (name == "Hired Claw")
            {
                await Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);
                await game.ResolveAsync();
            }
            game.AddMana(game.Alice, name == "Hired Claw" ? "1R" : "1G");
            var ability = subject.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
            Assert.True(await game.ActivateAsync(game.Alice, ability));
        }
        if (blink) await Cast(game, game.Alice, "Cloudshift", "W", subject);
        await game.ResolveAsync();

        Assert.Equal(blink, original != subject.Ref);
        Assert.Equal(ZoneType.Battlefield, subject.Zone);
        Assert.Equal(counters, subject.Counters.Count(name == "Joraga Treespeaker" ? CounterType.Level : CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheCurrentOrLastControllerDrawsAndChoosesTheDiscard(int seats, bool dies)
    {
        using var game = Table(seats);
        var shredder = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        var original = shredder.Ref;
        var discard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Bob).QueueFromHand(discard);
        var events = game.Record<KeywordActionEvent>();
        await SecondSpell(game);
        await Steal(game, shredder, game.Bob);
        if (dies)
        {
            await Cast(game, game.Bob, "Murder", "1BB", shredder);
            await ResolveTop(game);
            Assert.Equal(ZoneType.Graveyard, shredder.Zone);
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, discard.Zone);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Equal("Wastes", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
        Assert.Equal(dies ? 0 : 1, shredder.Counters.Count(CounterType.PlusOnePlusOne));
        var action = Assert.Single(events, e => e.Action == KeywordActionFamilies.Connive);
        Assert.Same(game.Bob, action.Player);
        Assert.Equal(original, action.Subject);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheOriginalAndACopyEachConniveEvenWhenDiscardGoesToExile(int seats)
    {
        using var game = Table(seats);
        await game.EnterAsync(game.Bob, "Rest in Peace");
        await game.ResolveAsync();
        var shredder = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        game.Script(game.Bob).QueueFromPile(_ => shredder);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        var alice = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var bob = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(alice);
        game.Script(game.Bob).QueueFromHand(bob);
        var events = game.Record<KeywordActionEvent>();
        await SecondSpell(game);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, alice.Zone);
        Assert.Equal(ZoneType.Exile, bob.Zone);
        Assert.Equal(1, shredder.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Collection(events.Where(e => e.Action == KeywordActionFamilies.Connive),
            first => Assert.Equal(copy.Ref, first.Subject),
            second => Assert.Equal(shredder.Ref, second.Subject));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task VaultWithNoDeathsProducesNoConniveEvent(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Swamp");
        var vault = game.Place(game.Alice, "Spymaster's Vault");
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var events = game.Record<KeywordActionEvent>();
        var ability = vault.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        game.AddMana(game.Alice, "B");
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        await game.ResolveAsync();

        Assert.DoesNotContain(events, e => e.Action == KeywordActionFamilies.Connive);
        Assert.Equal(12, game.Alice.Zones.Library.CardsView.Count);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Equal(0, target.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Ratchet Bomb")]
    [InlineData("Echo Circlet")]
    [InlineData("Grist, the Hunger Tide")]
    public async Task BlinkInResponseToAnActivationDoesNotAffectTheReturnedPermanent(string name)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Nantuko Husk", "Wastes", "Wastes"]), playersGame: true);
        game.Place(game.Alice, "Displacer Kitten");
        var permanent = (Permanent)await game.EnterAsync(game.Alice, name);
        var original = permanent.Ref;
        var bearer = game.Place(game.Alice, "Grizzly Bears");
        if (name == "Grist, the Hunger Tide")
        {
            var plus = permanent.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plus, [])));
        }
        else if (name == "Echo Circlet")
        {
            game.AddMana(game.Alice, "1");
            Assert.True(await game.ActivateAsync(game.Alice, permanent.Abilities.OfType<EquipActivatedAbility>().Single(), bearer));
        }
        else
        {
            Assert.True(await game.ActivateAsync(game.Alice, permanent.Abilities.OfType<IActivatedAbility>().First()));
        }
        game.Script(game.Alice).QueueTargets([permanent]);
        await Cast(game, game.Alice, "Fog", "G");
        await game.ResolveAsync();

        Assert.NotEqual(original, permanent.Ref);
        Assert.Equal(ZoneType.Battlefield, permanent.Zone);
        Assert.Null(permanent.AttachedTo);
        Assert.Equal(0, permanent.Counters.Count(CounterType.Charge));
        if (name == "Grist, the Hunger Tide")
        {
            Assert.Equal(3, permanent.Counters.Count(CounterType.Loyalty));
            Assert.Equal(2, game.Alice.Zones.Graveyard.CardsView.Count(c => c.Name is "Nantuko Husk" or "Wastes"));
        }
    }

    [Theory]
    [InlineData("Mutavault", "1")]
    [InlineData("Dread Statuary", "4")]
    [InlineData("Lavaclaw Reaches", "1BR")]
    public async Task AnimationCannotFollowALandThroughExile(string name, string cost)
    {
        using var game = Table(2);
        var guardian = game.Place(game.Alice, "Felidar Guardian");
        var land = (Permanent)game.Place(game.Alice, name);
        var original = land.Ref;
        game.AddMana(game.Alice, cost);
        var animate = land.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        Assert.True(await game.ActivateAsync(game.Alice, animate));
        game.Script(game.Alice).QueueTargets([guardian]);
        game.Script(game.Alice).QueueTargets([land]);
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Alice, "Cloudshift", "W");
        await game.ResolveAsync();
        Assert.NotEqual(original, land.Ref);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.False(land.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheNewExplorationCanPutACounterOnAReturnedExplorer(bool path)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Grizzly Bears", "Grizzly Bears"]), playersGame: true);
        if (path) game.Place(game.Alice, "Path of Discovery");
        var explorer = (Permanent)await game.EnterAsync(game.Alice, path ? "Grizzly Bears" : "Cenote Scout");
        var original = explorer.Ref;
        var events = game.Record<CreatureExploredEvent>();
        await StackTriggers(game);
        await Cast(game, game.Alice, "Cloudshift", "W", explorer);
        await game.ResolveAsync();
        Assert.NotEqual(original, explorer.Ref);
        Assert.Equal(1, explorer.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Collection(events,
            first => Assert.Equal(explorer.Ref, first.ExploredObject),
            second => Assert.Equal(original, second.ExploredObject));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastThiefChoosesWhereTheCopiesNonlandGoes(bool stolenAgain)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]),
            new TestSeat(Deck: ["Grizzly Bears"]), new TestSeat(Deck: ["Llanowar Elves"]), playersGame: true);
        var donor = game.Place(game.Alice, "Merfolk Branchwalker");
        game.Script(game.Alice).QueueFromPile(donor);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        var events = game.Record<CreatureExploredEvent>();
        await StackTriggers(game);
        await Steal(game, copy, game.Bob);
        if (stolenAgain) await Steal(game, copy, game.Carol);
        var thief = stolenAgain ? game.Carol : game.Bob;
        game.Script(thief).QueueExploreKeepOnTop(false);
        await game.ResolveAsync();

        var explored = Assert.Single(events);
        Assert.Same(thief, explored.Controller);
        Assert.Equal(copy.Ref, explored.ExploredObject);
        Assert.Equal(stolenAgain ? "Llanowar Elves" : "Grizzly Bears", explored.RevealedCard!.Name);
        Assert.Contains(explored.RevealedCard, thief.Zones.Graveyard.CardsView);
        Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, ((Permanent)donor).Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ForkAfterTheStolenSourceDiesUsesItsLastControllerInTheFork()
    {
        using var game = Table(4);
        var shredder = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        var discard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        await SecondSpell(game);
        await Steal(game, shredder, game.Bob);
        await Cast(game, game.Bob, "Murder", "1BB", shredder);
        await ResolveTop(game);

        var fork = SandboxGame.From(game.Players, new GameRandom(103), Agent,
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.StackCopyIssues) + string.Join(", ", fork.State.OccurrenceIssues));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[discard.InstanceId].Zone);
        Assert.Equal("Wastes", Assert.Single(fork.Game.Players[1].Zones.Hand.CardsView).Name);
        Assert.Equal(ZoneType.Hand, discard.Zone);
        Assert.Equal(12, game.Bob.Zones.Library.CardsView.Count);

        game.Script(game.Bob).QueueFromHand(discard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, discard.Zone);

        static ScriptedAgent Agent(Player _)
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueFromHand(hand => hand.Single(c => c.Name == "Grizzly Bears"));
            return script;
        }
    }

    [Fact]
    public async Task AGrantedKeywordStaysWithTheOldObject()
    {
        using var game = Table(2);
        var subject = (Permanent)game.Place(game.Alice, "Ironclaw Buzzardiers");
        var original = subject.Ref;
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, subject.Abilities.OfType<IActivatedAbility>().Single()));
        await Cast(game, game.Alice, "Cloudshift", "W", subject);
        await game.ResolveAsync();
        Assert.NotEqual(original, subject.Ref);
        Assert.False(subject.HasEffectiveKeyword("Flying"));
    }

    [Fact]
    public async Task ADefinitionCannotPutACounterOnTheNewPermanent()
    {
        using var game = Table(2);
        game.Place(game.Alice, "Glorious Anthem");
        var ballista = (Permanent)await game.EnterAsync(game.Alice, "Walking Ballista");
        var original = ballista.Ref;
        game.AddMana(game.Alice, "4");
        var add = ballista.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 0);
        Assert.True(await game.ActivateAsync(game.Alice, add));
        await game.ResolveAsync();
        Assert.Equal(1, ballista.Counters.Count(CounterType.PlusOnePlusOne));

        game.AddMana(game.Alice, "4");
        Assert.True(await game.ActivateAsync(game.Alice, add));
        await Cast(game, game.Alice, "Cloudshift", "W", ballista);
        await game.ResolveAsync();
        Assert.NotEqual(original, ballista.Ref);
        Assert.Equal(ZoneType.Battlefield, ballista.Zone);
        Assert.Equal(0, ballista.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Ledger Shredder")]
    [InlineData("Merfolk Branchwalker")]
    public async Task TheOriginalStillActsForTheThiefAfterReturningToItsOwner(string name)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]),
            new TestSeat(Deck: ["Mountain", "Mountain"]), new TestSeat(), playersGame: true);
        var connive = name == "Ledger Shredder";
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var original = source.Ref;
        var events = game.Record<KeywordActionEvent>();
        if (connive)
        {
            game.Script(game.Bob).QueueFromHand(game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand));
            await SecondSpell(game);
        }
        else await StackTriggers(game);
        await Steal(game, source, game.Bob);
        await Cast(game, game.Bob, "Momentary Blink", "1W", source);
        await game.ResolveAsync();

        Assert.NotEqual(original, source.Ref);
        Assert.Same(game.Alice, source.Controller);
        Assert.Equal("Mountain", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
        var action = connive ? KeywordActionFamilies.Connive : KeywordActionFamilies.Explore;
        var old = Assert.Single(events, e => e.Action == action && e.Subject == original);
        Assert.Same(game.Bob, old.Player);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (connive) Assert.Empty(game.Alice.Zones.Hand.CardsView);
        else
        {
            var current = Assert.Single(events, e => e.Action == action && e.Subject == source.Ref);
            Assert.Same(game.Alice, current.Player);
            Assert.Equal("Island", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdaptOnlyActsAndAnnouncesForTheOriginalObject(bool blink)
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, "Aeromunculus");
        var original = source.Ref;
        var events = game.Record<KeywordActionEvent>();
        game.AddMana(game.Alice, "2GU");
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Single()));
        if (blink) await Cast(game, game.Alice, "Cloudshift", "W", source);
        await game.ResolveAsync();

        Assert.Equal(blink, original != source.Ref);
        Assert.Equal(blink ? 0 : 1, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (blink) Assert.DoesNotContain(events, e => e.Action == KeywordActionFamilies.Adapt);
        else Assert.Equal(original, Assert.Single(events, e => e.Action == KeywordActionFamilies.Adapt).Subject);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void UnprovedVariantsRemainRefused(int seats)
    {
        string[] names = ["Mob Lookout", "Raffine, Scheming Seer", "Jadelight Ranger", "Amalia Benavides Aguirre"];
        var refused = CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats);
        Assert.Equal(names.Order(), refused.Select(r => r.Name).Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AYoungHeroRoleCannotGrowTheCreatureThatReturns(bool blink)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Murder", "Cloudshift"],
            Battlefield: ["Swamp", "Swamp", "Swamp", "Plains", "Protective Parents", "Grizzly Bears"]), new Seat());
        var parents = table.In(table.Alice, ZoneType.Battlefield, "Protective Parents");
        var hero = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var original = hero.Ref;
        var murder = table.In(table.Alice, ZoneType.Hand, "Murder");
        var cloudshift = table.In(table.Alice, ZoneType.Hand, "Cloudshift");
        table.PreferTargets.Add(parents.InstanceId);
        table.PreferTargets.Add(hero.InstanceId);
        table.Attack.Add(hero.InstanceId);
        var main = table.InMain(() => LiveTable.Cast(murder));
        await table.RunAsync(prompt => blink && hero.IsTapped && table.StackCount == 1 && cloudshift.Zone == ZoneType.Hand
            ? LiveTable.Cast(cloudshift) : main(prompt));

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, parents.Zone);
        Assert.Equal(blink, original != hero.Ref);
        Assert.Equal(blink ? 0 : 1, hero.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task APreventedDiscardStillConnivesWithoutPlacingACounter()
    {
        using var game = Table(3);
        var source = (Permanent)game.Place(game.Alice, "Ledger Shredder");
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(card);
        game.Services.Replacements.Register<ZoneMoveIntent>(new PreventDiscard(card));
        var actions = game.Record<KeywordActionEvent>();
        var discards = game.Record<DiscardedEvent>();

        await SecondSpell(game);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, card.Zone);
        Assert.Empty(discards);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(source.Ref, Assert.Single(actions, e => e.Action == KeywordActionFamilies.Connive).Subject);
    }

    private sealed class PreventDiscard(ICard chosen) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.FromZone == ZoneType.Hand && intent.ToZone == ZoneType.Graveyard && intent.Card == chosen;
        public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) => null;
        public bool OneShot => true;
        public object? Tag => null;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VaultConnivesOnceForTwoDeathsOnlyWhileTheTargetIsLegal(bool blink)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Swamp");
        var vault = game.Place(game.Alice, "Spymaster's Vault");
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var original = target.Ref;
        foreach (var player in new[] { game.Bob, game.Carol })
        {
            await Cast(game, game.Alice, "Murder", "1BB", game.Place(player, "Grizzly Bears"));
            await game.ResolveAsync();
        }
        var first = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        var second = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(first);
        game.Script(game.Alice).QueueFromHand(second);
        var actions = game.Record<KeywordActionEvent>();
        game.AddMana(game.Alice, "B");
        var ability = vault.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        if (blink) await Cast(game, game.Alice, "Cloudshift", "W", target);
        await game.ResolveAsync();

        Assert.Equal(blink, original != target.Ref);
        Assert.Equal(blink ? 0 : 2, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(blink ? ZoneType.Hand : ZoneType.Graveyard, first.Zone);
        Assert.Equal(first.Zone, second.Zone);
        if (blink) Assert.DoesNotContain(actions, e => e.Action == KeywordActionFamilies.Connive);
        else
        {
            var action = Assert.Single(actions, e => e.Action == KeywordActionFamilies.Connive);
            Assert.Equal(2, action.Amount);
            Assert.Equal(original, action.Subject);
        }
    }

    [Fact]
    public async Task AWaitingExplorationUsesTheLastControllersLibraryInTheFork()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]),
            new TestSeat(Deck: ["Mountain"]), new TestSeat(), playersGame: true);
        var explorer = (Permanent)await game.EnterAsync(game.Alice, "Seekers' Squire");
        await StackTriggers(game);
        await Steal(game, explorer, game.Bob);
        await Cast(game, game.Alice, "Murder", "1BB", explorer);
        await ResolveTop(game);

        var fork = SandboxGame.From(game.Players, new GameRandom(104), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.StackCopyIssues));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal("Mountain", Assert.Single(fork.Game.Players[1].Zones.Hand.CardsView).Name);
        Assert.Empty(fork.Game.Players[0].Zones.Hand.CardsView);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        await game.ResolveAsync();
        Assert.Equal("Mountain", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
    }
}
