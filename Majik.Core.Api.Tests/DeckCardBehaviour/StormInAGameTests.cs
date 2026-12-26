using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #3593 — storm (CR 702.40a: "copy it for each other spell that was cast before
/// it this turn") in real games, with the cards as a deck builds them. The count
/// is of every player's casts, in the order they were cast (CR 601.2i); a copy
/// that is not cast is not one of them (CR 707.10), a cast copy is (CR 707.12).
/// </summary>
public sealed class StormInAGameTests
{
    private static string[] Lands(string name, int count) => Enumerable.Repeat(name, count).ToArray();

    // ================================================================ Each storm card (CR 702.40a)

    [Fact]
    [Validates("Grapeshot", 1)]
    [Validates("Grapeshot", 2)]
    public async Task Grapeshot_AfterTwoSpells_DealsDamageThreeTimes()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Grapeshot"], Battlefield: Lands("Mountain", 4)),
            new Seat());
        var shot = t.In(t.Alice, ZoneType.Hand, "Grapeshot");
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t, BoltBob(t), BoltBob(t), Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().Equal("Bob", "Bob", "Bob");
        t.Bob.LifeTotal.Should().Be(20 - 6 - 3);
        shot.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Grapeshot_TheCopies_MayChooseNewTargets()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Grapeshot"], Battlefield: Lands("Mountain", 3)),
            new Seat(Battlefield: ["Memnite"]));
        var memnite = t.In(t.Bob, ZoneType.Battlefield, "Memnite");
        t.TargetAnswer = prompt => prompt.Label?.Contains("(copy)") == true
            ? new ChooseTargetsCommand([memnite.InstanceId])
            : null;
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t, BoltBob(t), Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().BeEquivalentTo(["Memnite", "Bob"]);
        memnite.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [Validates("Brain Freeze", 1)]
    [Validates("Brain Freeze", 2)]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Brain Freeze", "Storm")]
    public async Task BrainFreeze_AfterTwoSpells_MillsNine()
    {
        // {1}{U}: one Island is enough beside the Mountains.
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Brain Freeze"],
                Battlefield: ["Mountain", "Mountain", "Island", "Mountain"]),
            new Seat());

        await Play(t, BoltBob(t), BoltBob(t), Cast(t, t.Alice, "Brain Freeze", targets: [t.Bob.Id]));

        t.Bob.Zones.Graveyard.GetCards().Should().HaveCount(9);
    }

    [Fact]
    [Validates("Tendrils of Agony", 1)]
    [Validates("Tendrils of Agony", 2)]
    public async Task TendrilsOfAgony_AfterTwoSpells_DrainsSix()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Tendrils of Agony"],
                Battlefield: ["Mountain", "Mountain", .. Lands("Swamp", 4)]),
            new Seat());

        await Play(t, BoltBob(t), BoltBob(t), Cast(t, t.Alice, "Tendrils of Agony", targets: [t.Bob.Id]));

        t.Bob.LifeTotal.Should().Be(20 - 6 - 6);
        t.Alice.LifeTotal.Should().Be(26);
    }

    [Fact]
    [Validates("Tendrils of Agony", 1)]
    public async Task TendrilsOfAgony_CanTargetItsOwnController()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Tendrils of Agony"], Battlefield: Lands("Swamp", 4)),
            new Seat());

        await Play(t, Cast(t, t.Alice, "Tendrils of Agony", targets: [t.Alice.Id]));

        (t.Alice.LifeTotal, t.Bob.LifeTotal).Should().Be((20, 20), "she loses 2 and gains 2 (CR 115.1)");
        t.Prompts.Should().Contain(p => p.PlayerCandidates != null
            && p.PlayerCandidates.Any(c => c.Id == t.Alice.Id));
    }

    [Fact]
    [Validates("Empty the Warrens", 1)]
    [Validates("Empty the Warrens", 2)]
    public async Task EmptyTheWarrens_AfterTwoSpells_MakesSixGoblins()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Empty the Warrens"], Battlefield: Lands("Mountain", 6)),
            new Seat());

        await Play(t, BoltBob(t), BoltBob(t), Cast(t, t.Alice, "Empty the Warrens"));

        t.Alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Where(c => c.HasSubtype(CardSubtype.Goblin)).Should().HaveCount(6)
            .And.OnlyContain(c => c.IsToken && c.Power == 1 && c.Toughness == 1
                && CardColors.GetColors(c).SetEquals(new[] { ManaColor.Red }));
    }

    [Fact]
    [Validates("Stormscale Scion", 2)]
    [Validates("Stormscale Scion", 3)]
    public async Task StormscaleScion_AfterTwoSpells_TheCopiesBecomeTokenScions()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt", "Stormscale Scion"],
                Battlefield: [.. Lands("Mountain", 8), "Memnite"]),
            new Seat(Battlefield: ["Shivan Dragon"]));
        var theirs = (Creature)t.In(t.Bob, ZoneType.Battlefield, "Shivan Dragon");
        var memnite = (Creature)t.In(t.Alice, ZoneType.Battlefield, "Memnite");

        await Play(t, BoltBob(t), BoltBob(t), Cast(t, t.Alice, "Stormscale Scion"));

        var scions = t.Alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Where(c => c.Name == "Stormscale Scion").ToList();
        scions.Should().HaveCount(3);
        scions.Should().ContainSingle(c => !c.IsToken);
        // Each token is a copy of the spell (CR 707.2, 608.3f): the whole card,
        // so each of the three gets +1/+1 from the two others.
        scions.Should().OnlyContain(c => c.Power == 6 && c.Toughness == 6
            && c.ManaCostValue.ToString() == scions[0].ManaCostValue.ToString()
            && c.Abilities.OfType<KeywordAbility>().Any(k => k.Keyword == "Flying"));
        // "Other Dragons you control".
        (theirs.Power, memnite.Power).Should().Be((5, 1));
    }

    [Fact]
    [Validates("Flusterstorm", 1)]
    [Validates("Flusterstorm", 2)]
    public async Task Flusterstorm_AfterTwoSpells_CountersTheBolt_ThroughItsCopies()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Flusterstorm"], Battlefield: ["Mountain", "Island"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: Lands("Mountain", 3)));
        var theirs = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");

        await Play(t,
            BoltBob(t),
            Cast(t, t.Bob, "Lightning Bolt", targets: [t.Alice.Id]),
            Cast(t, t.Alice, "Flusterstorm", when: () => theirs.Zone == ZoneType.Stack));

        // Three Flusterstorms: Bob pays for two and has no land left for the third.
        t.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(land => land.IsTapped);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.LifeTotal.Should().Be(20);
    }

    // ================================================================ Every player's casts (CR 702.40a)

    [Fact]
    public async Task ThreeSeats_EachOpponentsSpellCounts()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Grapeshot"], Battlefield: Lands("Mountain", 2)),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            Cast(t, t.Bob, "Lightning Bolt", targets: [t.Alice.Id]),
            Cast(t, t.Carol, "Lightning Bolt", targets: [t.Alice.Id]),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().HaveCount(3);
    }

    [Fact]
    public async Task InAnOpponentsTurn_TheCountIsTheirSpellsToo()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Brain Freeze"], Battlefield: ["Island", "Island"]),
            new Seat(Hand: ["Lightning Bolt", "Lightning Bolt"], Battlefield: Lands("Mountain", 2)));

        await Play(t, maxTurns: 2,
            Cast(t, t.Bob, "Lightning Bolt", when: () => !t.AliceTurn && t.IsMain, targets: [t.Alice.Id]),
            Cast(t, t.Bob, "Lightning Bolt", when: () => !t.AliceTurn && t.IsMain, targets: [t.Alice.Id]),
            Cast(t, t.Alice, "Brain Freeze", when: () => !t.AliceTurn && t.StackCount == 0, targets: [t.Bob.Id]));

        // His two Bolts, and nine milled.
        t.Bob.Zones.Graveyard.GetCards().Should().HaveCount(11);
    }

    [Fact]
    public async Task ASpellCastAfterTheStormSpell_IsNotCounted()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Grapeshot"], Battlefield: Lands("Mountain", 3)),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            BoltBob(t),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]),
            Cast(t, t.Bob, "Lightning Bolt", when: () => StormWaits(t), targets: [t.Alice.Id]));

        hits.Should().HaveCount(2);
        t.Alice.LifeTotal.Should().Be(17, "Bob's Bolt was cast with the storm trigger waiting");
    }

    // ================================================================ What was cast (CR 601.2i, 707.10, 707.12)

    [Fact]
    public async Task ACopyOfASpell_IsNotCounted()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Grapeshot"], Battlefield: Lands("Mountain", 3)),
            new Seat(Hand: ["Reverberate"], Battlefield: Lands("Mountain", 2)));
        var mine = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            BoltBob(t),
            Cast(t, t.Bob, "Reverberate", when: () => mine.Zone == ZoneType.Stack),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().HaveCount(3, "the Bolt and Reverberate were cast; Reverberate's copy was not");
    }

    [Fact]
    public async Task StormsOwnCopies_AreNotCounted()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Grapeshot", "Grapeshot"], Battlefield: Lands("Mountain", 5)),
            new Seat());
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            BoltBob(t),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().HaveCount(2 + 3);
    }

    [Fact]
    public async Task ACounteredSpell_StillCounts()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Counterspell", "Grapeshot"], Battlefield: ["Island", "Island", "Mountain", "Mountain"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var theirs = t.In(t.Bob, ZoneType.Hand, "Lightning Bolt");
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            Cast(t, t.Bob, "Lightning Bolt", targets: [t.Alice.Id]),
            Cast(t, t.Alice, "Counterspell", when: () => theirs.Zone == ZoneType.Stack),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]));

        hits.Should().HaveCount(3);
    }

    [Fact]
    public async Task TheStormSpellCountered_ItsTriggerStillCopiesIt()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Lightning Bolt", "Grapeshot"], Battlefield: Lands("Mountain", 3)),
            new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"]));
        var shot = t.In(t.Alice, ZoneType.Hand, "Grapeshot");
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t,
            BoltBob(t),
            Cast(t, t.Alice, "Grapeshot", targets: [t.Bob.Id]),
            Cast(t, t.Bob, "Counterspell", when: () => StormWaits(t)));

        hits.Should().Equal("Bob");
        shot.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task APlayerWhoLeft_LeavesTheirCastInTheCount()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Grapeshot"], Battlefield: Lands("Mountain", 2)),
            new Seat(),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        var hits = DamageFrom(t, "Grapeshot");
        var bolt = t.In(t.Carol, ZoneType.Hand, "Lightning Bolt");
        Task? concession = null;
        // She concedes while Alice is asked to act after the Bolt has resolved;
        // the departure asks Alice again.
        t.CancelPrompt = p =>
        {
            if (concession is not null || p.PlayerId != t.Alice.Id || bolt.Zone != ZoneType.Graveyard
                || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return false;
            concession = t.Facade.ConcedeAsync(t.Carol.Id);
            return true;
        };

        await Play(t,
            Cast(t, t.Carol, "Lightning Bolt", targets: [t.Alice.Id]),
            Cast(t, t.Alice, "Grapeshot", when: () => concession is not null && t.IsMain && t.StackCount == 0,
                targets: [t.Bob.Id]));

        await concession!.WaitAsync(HangGuard.Bound);
        t.Carol.HasLost.Should().BeTrue();
        hits.Should().HaveCount(2);
    }

    [Fact]
    public async Task ACastCopy_Counts()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Grapeshot"], Battlefield: ["Demilich", .. Lands("Mountain", 3)], Graveyard: ["Lightning Bolt"]),
            new Seat());
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Demilich").InstanceId);
        var hits = DamageFrom(t, "Grapeshot");

        await Play(t, Cast(t, t.Alice, "Grapeshot",
            when: () => t.Facade.CurrentPhase == StepStateType.PostCombatMain && t.StackCount == 0, targets: [t.Bob.Id]));

        t.Bob.LifeTotal.Should().Be(20 - 4 - 3 - 2, "Demilich, the cast copy of the Bolt, then Grapeshot twice");
        hits.Should().HaveCount(2, "the cast copy was cast before it (CR 707.12)");
    }

    // #350947752 — CR 707.12: a copy that is cast is a cast, so "cast or copy" triggers once for it, not twice; a storm
    // copy (CR 702.40a) is put on the stack and triggers once. Witherbloom Pledgemage gains 1 life for each.
    [Fact]
    public async Task ACastCopy_TriggersCastOrCopyOnce()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Grapeshot"], Battlefield: ["Demilich", "Witherbloom Pledgemage", .. Lands("Mountain", 3)],
                Graveyard: ["Lightning Bolt"]),
            new Seat());
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Demilich").InstanceId);

        await Play(t, Cast(t, t.Alice, "Grapeshot",
            when: () => t.Facade.CurrentPhase == StepStateType.PostCombatMain && t.StackCount == 0, targets: [t.Bob.Id]));

        t.Alice.LifeTotal.Should().Be(20 + 3, "the cast copy of the Bolt, Grapeshot and its one copy");
    }

    // ================================================================ The script

    /// <summary>One thing a seat does at its priority: when it may, what, and the
    /// targets it then names, in prompt order.</summary>
    private sealed record Turn(Player Seat, Func<bool> When, Func<GameCommand> Command, Guid[] Targets);

    private static Turn Cast(LiveTable t, Player seat, string name, Func<bool>? when = null, Guid[]? targets = null)
    {
        ICard? card = null;
        // The nth Turn naming the same card takes the nth copy still in hand.
        return new Turn(seat, when ?? (() => t.AliceTurn && t.IsMain && t.StackCount == 0),
            () => LiveTable.Cast(card ??= seat.Zones.Hand.GetCards().First(c => c.Name == name)), targets ?? []);
    }

    private static Turn BoltBob(LiveTable t) => Cast(t, t.Alice, "Lightning Bolt", targets: [t.Bob.Id]);

    /// <summary>A storm trigger is the top of the stack.</summary>
    private static bool StormWaits(LiveTable t) =>
        t.Facade.LiveStack.Top is TriggeredAbility { KeywordName: "Storm" };

    private static Task Play(LiveTable t, params Turn[] turns) => Play(t, 1, turns);

    /// <summary>Plays the turns in order, each at its seat's first priority prompt
    /// where it may; everything else passes. Fails if one never happened.</summary>
    private static async Task Play(LiveTable t, int maxTurns, params Turn[] turns)
    {
        var next = 0;
        GameCommand? Act(PromptDto prompt)
        {
            if (next >= turns.Length || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return null;
            var turn = turns[next];
            if (prompt.PlayerId != turn.Seat.Id || !turn.When()) return null;
            next++;
            t.TargetOrder.Clear();
            foreach (var target in turn.Targets) t.TargetOrder.Enqueue(target);
            return turn.Command();
        }

        await t.RunAsync(Act, Act, maxTurns);

        t.Problems.Should().BeEmpty();
        next.Should().Be(turns.Length, "every step of the script is played");
    }

    private static List<string> DamageFrom(LiveTable t, string source)
    {
        var hits = new List<string>();
        t.Facade.EventBus.Subscribe<DamageDealtEvent>(e =>
        {
            if (e.SourceCard?.Name == source) hits.Add(e.TargetCard?.Name ?? e.TargetPlayer!.Name);
        });
        return hits;
    }
}
