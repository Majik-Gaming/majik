using System.Collections.Immutable;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>#6031, step 2 — a copy of a game that takes its own identities: <see cref="SeatCanonicalForm"/>.
/// What the game called anything is left in none of it, what was one stays one, and it plays on as the game
/// would.</summary>
[Trait("NotAGuard", "reads the fields of copies of set positions to compare them; scans no type and no source")]
public sealed class SeatCanonicalFormTests
{
    public static TheoryData<string> Positions => new()
    {
        "board", "waiting storm", "stacked storm", "departed storm", "waiting ward", "stacked ward",
        "two entries of one ability", "paid object", "returned target", "first draw", "face down", "divided damage",
    };

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task TrustedCopiesUnderOtherIdsAndClocks_ReadTheSame(string position)
    {
        var one = await Read(position, idSeed: 11, clockStart: 0);
        var other = await Read(position, idSeed: 99, clockStart: 5000);

        SeatForkReadout.Difference(one, other).Should().BeEmpty();
        one.Should().Be(other);

        static async Task<string> Read(string position, int idSeed, long clockStart)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(idSeed));
            using var live = await Position(position, clockStart);
            var (game, _) = Copy(live);
            SeatCanonicalForm.Apply(game);
            return SeatForkReadout.Of(game);
        }
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task NothingTheGameCalledAnythingIsLeft_AndTheGameIsNotTouched(string position)
    {
        // What two games of their own both hold is printed with the cards, and says nothing of either.
        HashSet<string> printed;
        using (var like = await Position(position))
            printed = Ids(SeatForkReadout.Of(like.Game));
        using var live = await Position(position);
        // A first copy, so that what reading a card allocates on it is there already.
        _ = Copy(live);
        var before = GameGraph.Of(live.Game).Describe();
        var liveIds = Ids(SeatForkReadout.Of(live.Game));
        liveIds.ExceptWith(printed);
        liveIds.Should().NotBeEmpty();

        var (game, _) = Copy(live);
        SeatCanonicalForm.Apply(game);
        var read = SeatForkReadout.Of(game);

        Ids(read).Intersect(liveIds).Should().BeEmpty();
        // CR 613.7 — no moment of the game: each was counted again, past where its clock can be.
        Regex.Matches(read, @"@(\d+)").Select(m => long.Parse(m.Groups[1].Value))
            .Where(moment => moment > 0 && moment < 1L << 40).Should().BeEmpty();
        GameGraph.Of(live.Game).Describe().Should().Be(before);
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task ARenamedCopyPlaysOnAsATrustedOne(string position)
    {
        using var live = await Position(position);
        var trusted = Copy(live);
        var renamed = Copy(live);
        var again = Copy(live);
        SeatCanonicalForm.Apply(renamed.Game);
        SeatCanonicalForm.Apply(again.Game);

        var expected = await PlayOn(trusted);
        var (first, second) = (await PlayOn(renamed), await PlayOn(again));

        first.Should().Be(expected);
        second.Should().Be(expected);
        SeatForkReadout.Difference(SeatForkReadout.Of(renamed.Game), SeatForkReadout.Of(again.Game)).Should().BeEmpty();
    }

    [Fact]
    public async Task ACopyOfARenamedCopy_IsRenamedAndPlaysOnToo()
    {
        using var live = await Position("board");
        var (game, state) = Copy(live);
        SeatCanonicalForm.Apply(game);
        var child = GameBuilder.BuildCopy(state.Players, game.Services.Stack, game.Services.TurnState,
            game.Services.Cards);

        var names = SeatCanonicalForm.Apply(child.Game);

        // Past every name of the copy it was made of.
        names.Values.Should().NotIntersectWith(names.Keys);
        var expected = await PlayOn(Copy(live));
        (await PlayOn(child)).Should().Be(expected);
    }

    [Fact]
    public void TheSetupBoundaryUsesTheWholeClock()
    {
        var clock = new LogicalClock();
        clock.GoOnFrom((long)int.MaxValue + 1);
        var live = GameBuilder.Build(new GameSetup([new("Alice", []), new("Bob", [])], null, new()) { Clock = clock });
        var (game, _) = GameBuilder.BuildCopy(live.Players);
        Assert.Equal(clock.Now, game.SetUpEnds);
        SeatCanonicalForm.Apply(game);
        game.SetUpEnds.Should().Be(0);
    }

    [Fact]
    public void ASlotlessGrantKeepsItsZeroIncarnation()
    {
        using var live = new TestGame();
        var bearer = live.Place(live.Alice, "Grizzly Bears");
        var from = live.Place(live.Alice, "Llanowar Elves", ZoneType.Exile);
        var origin = new GrantedAbilityOrigin("line", from.Name, from.InstanceId, bearer.Name, bearer.InstanceId);
        var grant = new ActivatedAbility(bearer, live.Alice, rebindSafe: true) { OnceEachTurn = true };
        bearer.AddAbility(grant.MarkGrantedFrom(origin));
        grant.CountUseOnTurn(1);
        var (game, state) = Copy(live);
        SeatCanonicalForm.Apply(game);

        var copy = state.CopyOf(bearer);
        copy.Abilities.OfType<ActivatedAbility>().Single().IsUsedUpOnTurn(1).Should().BeTrue();
        copy.TurnLedger.TurnUses!.Keys.Single().From.Should().Be(new ObjectRef(state.CopyOf(from).InstanceId, 0));
        bearer.TurnLedger.TurnUses!.Keys.Single().From.Should().Be(new ObjectRef(from.InstanceId, 0));
    }

    [Fact]
    public void CachedTurnKeysAndAWaitingFiringsUndoStillFindTheirLedgers()
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        var wall = live.Place(live.Alice, "Wall of Roots");
        var master = live.Place(live.Alice, "Elvish Warmaster");
        var elf = live.Place(live.Alice, "Llanowar Elves", ZoneType.Hand);
        var (game, state) = Copy(live);
        using var scope = game.EnterScope();
        var copiedWall = state.CopyOf(wall);
        var mana = copiedWall.Abilities.OfType<ManaAbility>().Single();
        copiedWall.NoteActivatedOnTurn(mana.OnceEachTurnLine!, game.TurnNumber);
        var flag = new TurnFlag(copiedWall, "line");
        flag.Set();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => flag.Set());
        var source = state.CopyOf(master);
        var trigger = source.Abilities.OfType<TriggeredAbility>().Single();
        // CR 734.1 — queue on the copy itself. An undo belongs to the action in progress.
        game.Services.Zones.MoveCard(state.CopyOf(elf), ZoneType.Hand, ZoneType.Battlefield, game.Players[0]);
        var triggers = game.Services.Triggers;
        triggers.QueuedSince(0).Should().ContainSingle();

        SeatCanonicalForm.Apply(game);

        mana.IsUsedUpThisTurn.Should().BeTrue();
        flag.IsSet.Should().BeTrue();
        source.TurnLedger.TimesUsedOnTurn(trigger.TurnUseKey, game.TurnNumber).Should().Be(1);
        triggers.Withdraw(triggers.QueuedSince(0));
        source.TurnLedger.TimesUsedOnTurn(trigger.TurnUseKey, game.TurnNumber).Should().Be(0);
    }

    [Fact]
    public void WhatWasBuiltInAnotherOrder_IsNamedByWhereItLies()
    {
        var one = Read(bearsFirst: true);
        var other = Read(bearsFirst: false);

        SeatForkReadout.Difference(one, other).Should().BeEmpty();

        static string Read(bool bearsFirst)
        {
            using var live = new TestGame();
            using var scope = live.Game.EnterScope();
            Card bears, warden;
            if (bearsFirst)
            {
                bears = (Card)live.Game.CreateCard(live.Alice, "Grizzly Bears");
                warden = (Card)live.Game.CreateCard(live.Alice, "Soul Warden");
            }
            else
            {
                warden = (Card)live.Game.CreateCard(live.Alice, "Soul Warden");
                bears = (Card)live.Game.CreateCard(live.Alice, "Grizzly Bears");
            }

            live.Place(live.Alice, bears);
            live.Place(live.Alice, warden);
            var (game, _) = Copy(live);
            SeatCanonicalForm.Apply(game);
            return SeatForkReadout.Of(game);
        }
    }

    // CR 613.7 — the order of timestamps, ties too, is what decides between effects in one layer.
    [Fact]
    public void TimestampsKeepTheirOrderAndTheirTies()
    {
        using var live = new TestGame();
        var cards = new[] { "Grizzly Bears", "Soul Warden", "Llanowar Elves", "Walking Corpse" }
            .Select(name => (Card)live.Place(live.Alice, name)).ToArray();
        cards[1].TakeStamp(cards[0].Timestamp);
        cards[3].TakeStamp(cards[2].Timestamp);
        var (game, state) = Copy(live);
        var copies = cards.Select(card => state.CopyOf(card)).ToArray();
        var before = copies.Select(card => card.Timestamp).ToArray();

        SeatCanonicalForm.Apply(game);

        var after = copies.Select(card => card.Timestamp).ToArray();
        for (var i = 0; i < after.Length; i++)
        for (var j = 0; j < after.Length; j++)
            after[i].CompareTo(after[j]).Should().Be(before[i].CompareTo(before[j]), "cards {0} and {1}", i, j);
        after.Should().NotIntersectWith(before);
    }

    // CR 400.7 — how often a card has moved is not kept, which of its objects are one move apart is. What the
    // copy still names of a card's history, such as the last known information of an object that left, keeps
    // its place in it: dropping that is step 3's.
    [Fact]
    public void ACardsMovesAreCountedFromTheFirstObjectTheCopyNames()
    {
        using var live = new TestGame();
        var held = (Card)live.Place(live.Alice, "Grizzly Bears");
        var (game, state) = Copy(live);
        var bears = state.CopyOf(held);
        // Forty moves old, with two earlier objects still named.
        bears.Rename(bears.InstanceId, 40, bears.Timestamp, 0);
        var named = new Containers { Refs = [new(bears.InstanceId, 33), new(bears.InstanceId, 39), bears.Ref] };
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(named.Hear);

        SeatCanonicalForm.Apply(game);

        var holder = named.Refs;
        holder.Select(one => one.CardId).Should().AllBeEquivalentTo(bears.InstanceId);
        // More than one move apart is two apart, one move apart stays one.
        (holder[1].Incarnation - holder[0].Incarnation).Should().Be(2);
        (holder[2].Incarnation - holder[1].Incarnation).Should().Be(1);
        holder[2].Incarnation.Should().BeLessThan(10);
        bears.Ref.Should().Be(holder[2]);
    }

    // CR 602.5b, 602.5c — a use this turn is counted against the objects and the ability, which are all renamed.
    [Fact]
    public async Task UsedOncePerTurnGrants_StayUsedUnderTheNewNames()
    {
        using var live = new TestGame();
        var bearer = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        var from = (Permanent)live.Place(live.Bob, "Grizzly Bears", ZoneType.Exile);
        var first = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        var second = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        var own = new ActivatedAbility(from, live.Bob, rebindSafe: true) { OnceEachTurn = true };
        from.AddAbility(own);
        static ActivatedAbility Grant(Permanent from, Permanent bearer, Player controller, Permanent by) =>
            GrantedActivatedAbilities.For([from], bearer, controller, by, _ => null).OfType<ActivatedAbility>().Single();
        var granted = Grant(from, bearer, live.Alice, first);
        bearer.AddAbility(granted);
        (await live.ActivateAsync(live.Alice, granted)).Should().BeTrue();
        await live.ResolveAsync();

        var (game, state) = Copy(live);
        var names = SeatCanonicalForm.Apply(game);

        var alice = state.PlayerFor(live.Alice);
        var (copiedFrom, copiedBearer) = ((Permanent)state.CopyOf(from), (Permanent)state.CopyOf(bearer));
        using var scope = game.EnterScope();
        var carried = copiedBearer.Abilities.OfType<ActivatedAbility>().Single();
        carried.IsUsedUpOnTurn(1).Should().BeTrue();
        carried.IsUsedUpOnTurn(2).Should().BeFalse();
        Grant(copiedFrom, copiedBearer, alice, (Permanent)state.CopyOf(first)).IsUsedUpOnTurn(1).Should().BeTrue("rebuilt");
        Grant(copiedFrom, copiedBearer, alice, (Permanent)state.CopyOf(second)).IsUsedUpOnTurn(1).Should().BeFalse("another grantor");
        carried.GrantedFrom!.GrantedById.Should().Be(state.CopyOf(first).InstanceId);
        carried.GrantedFrom.FromCardId.Should().Be(copiedFrom.InstanceId);
        names.Keys.Should().Contain([bearer.InstanceId, own.Id]);

        // A new object of the grantor grants a use of its own.
        var grantor = (Permanent)state.CopyOf(first);
        game.Services.Zones.MoveCard(grantor, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(grantor, ZoneType.Exile, ZoneType.Battlefield);
        Grant(copiedFrom, copiedBearer, alice, grantor).IsUsedUpOnTurn(1).Should().BeFalse("a new object");
    }

    // Every shape a value can be held in, the values the copy may share with its game among them.
    [Fact]
    public void WhatIsHeldInAnyContainer_IsRenamedThere()
    {
        using var live = new TestGame();
        var bears = (Card)live.Place(live.Alice, "Grizzly Bears");
        var (game, state) = Copy(live);
        var card = state.CopyOf(bears);
        var (id, one) = (card.InstanceId, card.Ref);
        var held = new Containers
        {
            Id = id,
            Maybe = id,
            Boxed = id,
            Refs = [one],
            Fixed = [id],
            Set = ImmutableHashSet.Create(one),
            Map = ImmutableDictionary<Guid, int>.Empty.Add(id, 3),
            List = ImmutableList.Create((id, one)),
            Queue = new([id]),
            Keys = new() { [new AbilityUseKey("line", one, one, id)] = 2 },
            Tuples = [(id, "text")],
        };
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(held.Hear);
        var (fixedBefore, mapBefore) = (held.Fixed, held.Map);

        var names = SeatCanonicalForm.Apply(game);

        var (name, renamed) = (names[id], card.Ref);
        name.Should().Be(card.InstanceId).And.NotBe(id);
        held.Id.Should().Be(name);
        held.Maybe.Should().Be(name);
        held.Boxed.Should().Be(name);
        held.Refs.Should().Equal(renamed);
        held.Fixed.Should().Equal(name);
        held.Set.Contains(renamed).Should().BeTrue();
        held.Map[name].Should().Be(3);
        held.List.Should().Equal((name, renamed));
        held.Queue.Should().Equal(name);
        held.Keys[new AbilityUseKey("line", renamed, renamed, name)].Should().Be(2);
        held.Tuples.Contains((name, "text")).Should().BeTrue();
        // What may be the game's was replaced where the copy holds it, and is as it was.
        fixedBefore.Should().Equal(id);
        mapBefore.Should().ContainKey(id);
    }

    private sealed class Containers
    {
        public Guid Id;
        public Guid? Maybe;
        public object Boxed = null!;
        public ObjectRef[] Refs = [];
        public ImmutableArray<Guid> Fixed;
        public ImmutableHashSet<ObjectRef> Set = [];
        public ImmutableDictionary<Guid, int> Map = null!;
        public ImmutableList<(Guid, ObjectRef)> List = [];
        public Queue<Guid> Queue = new();
        public Dictionary<AbilityUseKey, int> Keys = [];
        public HashSet<(Guid, string)> Tuples = [];

        // Held by the copy's bus as a delegate's target: an object of its own, which is written where it lies.
        public void Hear(StackObjectResolvedEvent e) { }
    }

    // CR 702.26a, 702.26g — the seat a phased-out permanent returns for and what it returns with are identities too.
    [Fact]
    public void APhasedOutPermanentKeepsItsReturnSeatAndItsRootUnderTheNewNames()
    {
        using var live = new TestGame();
        var host = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        var other = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        host.SetPhasedStatus(new(live.Bob.Id));
        other.SetPhasedStatus(new(live.Bob.Id, host.Ref));
        var (game, state) = Copy(live);

        SeatCanonicalForm.Apply(game);

        var (copiedHost, copiedOther) = ((Permanent)state.CopyOf(host), (Permanent)state.CopyOf(other));
        var seat = state.PlayerFor(live.Bob).Id;
        seat.Should().NotBe(live.Bob.Id);
        copiedHost.Phasing.Should().Be(new PhasedStatus(seat));
        copiedOther.Phasing.Should().Be(new PhasedStatus(seat, copiedHost.Ref));
        game.Players[0].Zones.Battlefield.CardsView.Should().BeEmpty();
        host.Phasing.Should().Be(new PhasedStatus(live.Bob.Id));
    }

    // CR 401.2 — a card's place in the deck list says where it started in the library.
    [Fact]
    public async Task NoPlaceInADeckListIsKept()
    {
        using var live = await Position("board");
        var (game, state) = Copy(live);
        game.ReplayInstances.Snapshot().Should().NotBeEmpty();

        SeatCanonicalForm.Apply(game);

        game.ReplayInstances.Snapshot().Should().BeEmpty();
        foreach (var player in state.Players)
        {
            var dealt = Enumerable.Range(0, player.DealtDeck.Count).Select(i => player.DealtDeck[i]).ToArray();
            dealt.Should().NotBeEmpty();
            // What a card prints orders the list, then what it is called now.
            dealt.Should().Equal(dealt.OrderBy(card => card.IsLand).ThenBy(card => card.ManaValue)
                .ThenBy(card => string.Join(",", card.Subtypes.Select(type => ((int)type).ToString("D5"))),
                    StringComparer.Ordinal)
                .ThenBy(card => card.Id));
            player.DealtDeck.IndexOf(dealt[0].Id).Should().Be(0);
        }
    }

    [Fact]
    public void AGameThatIsNotACopy_IsNotRenamed()
    {
        using var live = new TestGame();
        var bears = (Card)live.Place(live.Alice, "Grizzly Bears");
        var id = bears.InstanceId;

        var rename = () => SeatCanonicalForm.Apply(live.Game);

        rename.Should().Throw<InvalidOperationException>();
        bears.InstanceId.Should().Be(id);
    }

    [Fact]
    public void WhatCannotBeRenamed_FailsAndIsNotLeft()
    {
        using var live = new TestGame();
        var bears = (Card)live.Place(live.Alice, "Grizzly Bears");
        var (game, _) = Copy(live);
        // A set ordered by the ids it holds: walked into, it would still be in the order of the old ones.
        var sorted = new SortedSet<Guid> { bears.InstanceId };
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => sorted.Clear());

        var rename = () => SeatCanonicalForm.Apply(game);

        rename.Should().Throw<NotSupportedException>().WithMessage("*SortedSet*");
    }

    [Fact]
    public void ACopyThatReachesItsGame_IsRefusedBeforeAnythingIsWritten()
    {
        using var live = new TestGame();
        var bears = (Card)live.Place(live.Alice, "Grizzly Bears");
        var id = bears.InstanceId;
        var (game, _) = Copy(live);
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => bears.ToString());

        var rename = () => SeatCanonicalForm.Apply(game);

        rename.Should().Throw<InvalidOperationException>().WithMessage("*another game*");
        bears.InstanceId.Should().Be(id);
    }

    // What an object's triggered abilities are told apart by counts every one made before (the game's history).
    [Fact]
    public async Task ReplaySlotsAreNumberedFromTheCopysOwn()
    {
        using var live = new TestGame();
        var terror = (Card)live.Place(live.Bob, "Tolarian Terror");
        // As on a card whose text made five abilities before this one.
        for (var i = 0; i < 5; i++) terror.NextReplayTriggerSlot();
        terror.Abilities.OfType<TriggeredAbility>().Single().RenumberReplaySlot(5);
        var shock = (Card)live.Place(live.Alice, "Shock", ZoneType.Hand);
        live.SetTurn(live.Alice);
        live.AddMana(live.Alice, "R");
        (await live.CastAsync(live.Alice, shock, terror)).Should().BeTrue();
        var (game, state) = Copy(live);
        var firing = (TriggeredAbility)game.Services.Triggers.WaitingOrDelayed.Single();
        firing.ReplayTriggerSlot.Should().BeGreaterThanOrEqualTo(5);

        SeatCanonicalForm.Apply(game);

        firing.ReplayTriggerSlot.Should().Be(0);
        state.CopyOf(terror).NextReplayTriggerSlot().Should().Be(1);
    }

    // CR 603.10a — last known information keeps the order the objects left in, under the new names.
    [Fact]
    public void DepartedObjectsKeepTheOrderTheyLeftIn()
    {
        using var live = new TestGame();
        var left = new[] { "Walking Corpse", "Grizzly Bears", "Llanowar Elves", "Soul Warden" }
            .Select(name => (Card)live.Place(live.Alice, name)).ToArray();
        foreach (var card in left) live.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard);
        var (game, _) = Copy(live);
        var before = game.Memory.DepartedNames()!.ToArray();

        var names = SeatCanonicalForm.Apply(game);

        var after = game.Memory.DepartedNames()!.ToArray();
        after.Select(one => one.Value.ToString()).Should().Equal(before.Select(one => one.Value.ToString()));
        after.Select(one => one.Key.CardId).Should().Equal(before.Select(one => names[one.Key.CardId]));
    }

    // What a copy could not carry is reported by the ids of the copy, which are renamed with it.
    [Fact]
    public async Task WhatAnIncompleteCopyReports_IsRenamedToo()
    {
        using var live = await Position("two entries of one ability");
        var ward = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        using (live.Game.EnterScope())
            ward.RestoreFiring(ward.Firing with { TargetingEntry = live.Services.Stack.Top });
        var (game, _) = GameBuilder.BuildCopy(live.Players, live.Services.Stack, live.Services.TurnState,
            live.Services.Cards);
        var issues = game.Services.Triggers.CopyIssues;
        issues.Should().NotBeEmpty();

        var names = SeatCanonicalForm.Apply(game);

        game.Services.Triggers.CopyIssues.Select(issue => issue.FiringId)
            .Should().Equal(issues.Select(issue => names[issue.FiringId]));
    }

    [Fact]
    public async Task IncompleteEntriesAndInterruptedFiringsReportTheRenamedEntry()
    {
        using var live = await Position("stacked ward");
        var stack = live.Services.Stack;
        var entry = stack.TopEntryId!.Value;
        stack.CurrentlyResolving = stack.Pop();
        stack.CurrentlyResolvingEntryId = entry;
        var spell = stack.TopEntryId!.Value;
        // No stack selected. The seated stack reports its omitted spell and its interrupted firing.
        var (game, state) = GameBuilder.BuildCopy(live.Players);
        var names = SeatCanonicalForm.Apply(game);

        state.StackCopyIssues.Single().EntryId.Should().Be(names[spell]);
        state.OccurrenceIssues.Single().EntryId.Should().Be(names[entry]);
        stack.TopEntryId.Should().Be(spell);
        stack.CurrentlyResolvingEntryId.Should().Be(entry);
    }

    // CR 603.3 — a repeat firing's entry id is derived from its ability's id (StackEntryIds).
    [Fact]
    public void AHighRepeatNumberSurvivesRemovalOfTheEarlierEntries()
    {
        using var live = new TestGame();
        var wings = (Permanent)live.Place(live.Alice, "Wings of the Guard");
        var ability = Melee.Build(wings, live.Alice);
        var stack = live.Services.Stack;
        for (var i = 0; i <= 7; i++) stack.Push(ability);
        foreach (var entry in stack.TargetableEntries().Take(7)) stack.Remove(entry).Should().BeTrue();
        var (game, _) = Copy(live);
        SeatCanonicalForm.Apply(game);
        var renamed = game.Services.Stack;
        renamed.TopEntryId.Should().Be(StackEntryIds.Repeat(renamed.Top!.Id, 7));
    }

    [Fact]
    public async Task ARepeatFiringsEntryIsStillNamedAfterItsAbility()
    {
        using var live = await Position("two entries of one ability");
        var (game, _) = Copy(live);

        SeatCanonicalForm.Apply(game);

        var ability = game.Services.Stack.GetAll().Select(entry => entry.Id).Distinct().Single();
        game.Services.Stack.GetEntryIds().Should()
            .BeEquivalentTo([ability, Majik.Core.Stack.StackEntryIds.Repeat(ability, 1)]);
    }

    [Fact]
    public void TheReadoutReadsAnArrayOfTheEnginesOwnTypes()
    {
        using var live = new TestGame();

        SeatForkReadout.Of(new object[] { new[] { live.Alice } }).Should().Contain("Player:");
    }

    // ── The positions ───────────────────────────────────────────────────

    private static async Task<TestGame> Position(string name, long clockStart = 0)
    {
        var deck = new[] { "Mountain", "Island", "Lightning Bolt", "Grizzly Bears", "Forest", "Island", "Sol Ring" };
        var live = new TestGame(alice: new() { Deck = deck }, bob: new() { Deck = deck },
            carol: new() { Deck = deck });
        if (clockStart > 0) ((LogicalClock)live.Game.Clock).GoOnFrom(clockStart);
        live.SetTurn(live.Alice);
        switch (name)
        {
            case "board":
                live.Place(live.Alice, "Grizzly Bears");
                live.Place(live.Alice, "Orcish Bowmasters");
                var jace = (Permanent)live.Place(live.Alice, "Jace Beleren");
                live.Place(live.Alice, "Wall of Roots");
                live.Place(live.Bob, "Soul Warden");
                live.Place(live.Alice, "Lightning Bolt", ZoneType.Hand);
                live.Place(live.Bob, "Counterspell", ZoneType.Hand);
                live.Place(live.Bob, "Island", ZoneType.Graveyard);
                var elves = (Card)live.Place(live.Carol, "Llanowar Elves");
                var shock = (Card)live.Place(live.Alice, "Shock", ZoneType.Hand);
                (await live.ActAsync(live.Alice, new PriorityAction.ActivateLoyaltyAbility(
                    jace.Abilities.OfType<LoyaltyAbility>().First(), []))).Should().BeTrue();
                await live.ResolveAsync();
                live.AddMana(live.Alice, "R");
                (await live.CastAsync(live.Alice, shock, elves)).Should().BeTrue();
                await live.ResolveAsync();
                break;
            case "waiting storm" or "stacked storm" or "departed storm":
                var spent = (Card)live.Place(live.Alice, "Shock", ZoneType.Hand);
                var grapeshot = (Card)live.Place(live.Alice, "Grapeshot", ZoneType.Hand);
                live.AddMana(live.Alice, "R");
                (await live.CastAsync(live.Alice, spent, live.Bob)).Should().BeTrue();
                await live.ResolveAsync();
                live.AddMana(live.Alice, "1R");
                (await live.CastAsync(live.Alice, grapeshot, live.Carol)).Should().BeTrue();
                if (name == "departed storm")
                {
                    using var scope = live.Game.EnterScope();
                    OracleSpellBinder.CounterSpell(live.Services.Stack, (Majik.Core.Spells.Spell)live.Services.Stack.Top!)
                        .Should().BeTrue();
                }

                if (name != "waiting storm") live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
                break;
            case "waiting ward" or "stacked ward":
                var terror = (Card)live.Place(live.Carol, "Tolarian Terror");
                var targeting = (Card)live.Place(live.Alice, "Shock", ZoneType.Hand);
                live.AddMana(live.Alice, "R");
                (await live.CastAsync(live.Alice, targeting, terror)).Should().BeTrue();
                if (name == "stacked ward") live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
                break;
            case "two entries of one ability":
                var wings = (Permanent)live.Place(live.Alice, "Wings of the Guard");
                var guarded = (Permanent)live.Place(live.Carol, "Tolarian Terror");
                var shared = Melee.Build(wings, live.Alice);
                var ward = guarded.Abilities.OfType<TriggeredAbility>().Single(t => t.KeywordName == "Ward");
                using (live.Game.EnterScope())
                {
                    live.Services.Stack.Push(shared);
                    live.Services.Stack.Push(shared);
                    ward.RestoreFiring(ward.Firing with
                    {
                        TargetingEntry = new StackEntry(shared, live.Services.Stack.TopEntryId!.Value),
                    });
                    live.Services.Triggers.EnqueuePending(ward);
                }

                break;
            case "returned target":
                var returns = (Card)live.Place(live.Carol, "Llanowar Elves");
                var early = (Card)live.Place(live.Alice, "Shock", ZoneType.Hand);
                live.AddMana(live.Alice, "R");
                (await live.CastAsync(live.Alice, early, returns)).Should().BeTrue();
                // CR 400.7 — the same card, another object: the spell no longer has its target.
                live.Services.Zones.MoveCard(returns, ZoneType.Battlefield, ZoneType.Exile);
                live.Services.Zones.MoveCard(returns, ZoneType.Exile, ZoneType.Battlefield);
                break;
            case "first draw":
                live.Place(live.Alice, "Orcish Bowmasters");
                live.SetTurn(live.Bob);
                await live.BeginStepAsync(StepStateType.Draw);
                break;
            case "face down":
                var hidden = (Permanent)live.Place(live.Bob, "Grizzly Bears");
                var exiled = (Card)live.Place(live.Carol, "Soul Warden", ZoneType.Exile);
                using (live.Game.EnterScope())
                {
                    hidden.MarkFaceDown();
                    exiled.MarkExiledFaceDown([live.Carol]);
                }

                break;
            case "divided damage":
                var arc = live.Place(live.Alice, "Arc Lightning", ZoneType.Hand);
                var bear = live.Place(live.Bob, "Grizzly Bears");
                live.AddMana(live.Alice, "2R");
                live.Script(live.Alice).QueueTargets([bear, live.Carol]);
                live.Script(live.Alice).QueueDamageDivision(1, 2);
                (await live.CastAsync(live.Alice, arc)).Should().BeTrue();
                break;
            case "paid object":
                live.Place(live.Alice, "Grizzly Bears");
                var fling = (Card)live.Place(live.Alice, "Fling", ZoneType.Hand);
                live.AddMana(live.Alice, "1R");
                (await live.CastAsync(live.Alice, fling, live.Bob)).Should().BeTrue();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }

        return live;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // A copy as the bot's search builds one, before any driver is made over it: renaming is for a game
    // nobody runs.
    private static (Majik.Core.Game.Game Game, ClonedGame State) Copy(TestGame live)
    {
        var copy = GameBuilder.BuildCopy(live.Players, live.Services.Stack, live.Services.TurnState,
            live.Services.Cards);
        copy.State.IsComplete.Should().BeTrue("{0}", string.Join("; ",
            copy.State.StackCopyIssues.Select(issue => issue.ToString())
                .Concat(copy.State.OccurrenceIssues.Select(issue => issue.ToString()))));
        return copy;
    }

    // What everyone at the table sees after what is on the stack has resolved.
    private static async Task<string> PlayOn((Majik.Core.Game.Game Game, ClonedGame State) copy)
    {
        var (game, state) = copy;
        var agents = state.Players.ToDictionary(player => player, IPlayerAgent (_) =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            // CR 702.40a — a storm copy keeps the targets of the spell it copies.
            agent.QueueTargets([]);
            return agent;
        });
        var driver = game.Drive(agents, new GameRandom(7));
        using var open = driver.Open();
        driver.SetPosition(state.Players[0], 1, StepStateType.PreCombatMain);
        var resolved = new List<string>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e => resolved.Add(e.StackObject.GetType().Name));
        await driver.PriorityRoundAsync();
        return string.Join(" | ", state.Players.Select(player => player.Name + " " + player.LifeTotal + " "
                + string.Join(" ", GameStateCloner.ZoneTypes.ToArray().Select(zone => zone + ":" + string.Join(",",
                    player.Zones.GetZone(zone).CardsView.Cast<Card>().Select(card => card.Name
                        + (card is Permanent permanent
                            ? $"({permanent.MarkedDamage},{permanent.GetEffectivePower()})"
                            : "")))))))
            + " resolved " + string.Join(",", resolved);
    }

    private static HashSet<string> Ids(string read) =>
        Regex.Matches(read, "[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
            .Select(m => m.Value.Replace("-", "", StringComparison.Ordinal))
            .Where(id => id.Trim('0').Length > 0)
            .ToHashSet();
}
