using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5771 — "your Nth spell each turn" (CR 603.2) read from the players' turn
/// history, Cori-Steel Cutter's three printed lines, the triggered abilities
/// of a token's keywords (CR 702.108), and Arclight Phoenix's count.
/// </summary>
public sealed class NthSpellAndTokenKeywordsInAGameTests
{
    private const string Cutter = "Cori-Steel Cutter";
    private const string Bears = "Grizzly Bears";

    /// <summary>A noncreature spell with no target and no choice.</summary>
    private const string Fog = "Fog";

    private static readonly string[] Library = Enumerable.Repeat("Wastes", 12).ToArray();

    private static TestGame Table() => new(new(Deck: Library), new(Deck: Library), new(Deck: Library));

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static async Task<Card> Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, card, targets)).Should().BeTrue($"{name} is cast");
        await game.ResolveAsync();
        return card;
    }

    private static Task<Card> CastFog(TestGame game, Player caster) => Cast(game, caster, Fog, "G");

    /// <summary>Plays a whole turn, which starts the next turn's counts (CR 500.1), and stands
    /// in its main phase again.</summary>
    private static async Task NewTurn(TestGame game, Player active, int turn)
    {
        await game.RunTurnAsync(active, turn);
        game.SetTurn(active, turn: turn);
    }

    private static List<Creature> Monks(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken && c.Name is "Monk" or "Monk Token").ToList();

    private static (int, int) Pt(Permanent permanent) => (((Creature)permanent).Power, ((Creature)permanent).Toughness);

    private static int ProwessTriggers(Permanent permanent) =>
        permanent.Abilities.OfType<TriggeredAbility>().Count(t => t.KeywordName == "Prowess");

    private static void May(TestGame game, Player player, params bool[] answers)
    {
        foreach (var answer in answers) game.Script(player).QueueYesNo(answer);
    }

    private static ActivatedAbility Equip(Permanent equipment) =>
        equipment.Abilities.OfType<ActivatedAbility>().Single();

    private static SandboxGame Fork(TestGame game, IPlayerAgent? agent = null) => SandboxGame.From(game.Players,
        new GameRandom(1), _ => agent ?? new DeterministicBotAgent(), liveStack: game.Services.Stack,
        cardRepo: game.Services.Cards);

    private static async Task CastIn(SandboxGame fork, Player caster, Card card)
    {
        StartingMana.AddManaToPool(caster, Majik.Core.ValueObjects.ManaCost.Parse("G"));
        (await fork.Driver.ActAsync(caster, new PriorityAction.CastSpell(fork.State.CardMap[card.InstanceId], [])))
            .Should().BeTrue();
        await fork.Driver.PriorityRoundAsync();
    }

    private static async Task ToCombat(SandboxGame fork)
    {
        fork.Driver.BeginStep(StepStateType.BeginningOfCombat);
        await fork.Driver.PriorityRoundAsync();
    }

    // ── Flurry: the second spell each turn ──────────────────────────────

    [Fact]
    [Validates(Cutter, 2)]
    public async Task Flurry_MakesAMonkOnTheSecondSpellOfEveryTurn_AtThreeSeats()
    {
        using var game = Table();
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        Put(game, alice, Cutter);
        May(game, alice, true, true, true);

        await CastFog(game, alice);
        Monks(alice).Should().BeEmpty("the first spell");
        await CastFog(game, alice);
        Monks(alice).Should().ContainSingle();
        await CastFog(game, alice);
        Monks(alice).Should().ContainSingle("the third spell is not the second");

        await NewTurn(game, bob, 2);
        await CastFog(game, bob);
        await CastFog(game, bob);
        Monks(alice).Should().ContainSingle("Bob's spells are not yours");
        await CastFog(game, alice);
        await CastFog(game, alice);
        Monks(alice).Should().HaveCount(2, "two spells on Bob's turn");

        await NewTurn(game, carol, 3);
        await CastFog(game, alice);
        await NewTurn(game, alice, 4);
        await CastFog(game, alice);
        Monks(alice).Should().HaveCount(2, "one spell in each of two turns");
        await CastFog(game, alice);
        Monks(alice).Should().HaveCount(3);
    }

    [Fact] // Regression guard: CR 603.2, each Cutter triggers for itself.
    public async Task Flurry_TwoCutters_MakeTwoMonks()
    {
        using var game = Table();
        var first = Put(game, game.Alice, Cutter);
        var second = Put(game, game.Alice, Cutter);
        May(game, game.Alice, true, true);

        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().HaveCount(2);
        new[] { first.AttachedTo, second.AttachedTo }.Should().BeEquivalentTo(Monks(game.Alice),
            "each Cutter attaches itself to the Monk it made");
    }

    [Fact] // CR 603.2: the count is the player's, not what the Cutter saw.
    public async Task Flurry_CountsASpellCastBeforeTheCutterEntered()
    {
        using var game = Table();
        await CastFog(game, game.Alice);
        game.Enter(game.Alice, Cutter);
        May(game, game.Alice, true);

        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().ContainSingle();
    }

    [Fact]
    public async Task Flurry_CountsTheCutterItselfAsTheFirstSpell()
    {
        using var game = Table();
        await Cast(game, game.Alice, Cutter, "1R");
        May(game, game.Alice, true);

        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().ContainSingle();
    }

    [Fact] // CR 603.2: it is not on the battlefield as it is cast.
    public async Task Flurry_TheCutterCastAsTheSecondSpell_DoesNotTrigger()
    {
        using var game = Table();
        await CastFog(game, game.Alice);
        await Cast(game, game.Alice, Cutter, "1R");
        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().BeEmpty();
    }

    [Fact] // Regression guard: CR 601.2i, a countered spell was cast.
    public async Task Flurry_ACounteredFirstSpellCounts()
    {
        using var game = Table();
        Put(game, game.Alice, Cutter);
        var first = game.Place(game.Alice, Fog, ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, first)).Should().BeTrue();
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Graveyard);
        May(game, game.Alice, true);

        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().ContainSingle();
    }

    [Fact] // Regression guard: CR 707.10, a copy of a spell is not cast.
    public async Task Flurry_ACopyOfASpellDoesNotCount()
    {
        using var game = Table();
        Put(game, game.Alice, Cutter);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        var cast = game.Services.Stack.Top!;
        game.Script(game.Alice).QueueTargets([game.Bob]); // CR 707.10c: the copy's target
        game.PushSpell(game.Alice, new Instant("Fixture Twin", "{U}") { Owner = game.Alice, Controller = game.Alice },
            new Effect("copy that spell", async resolution =>
                await Majik.Core.Services.SpellCopier.PushCopyAsync(resolution, game.Services.Stack, cast)));

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(14, "the Bolt and its copy");
        Monks(game.Alice).Should().BeEmpty("one spell was cast");
    }

    [Fact] // CR 603.5: "you may attach".
    public async Task Flurry_DeclinedAttach_LeavesTheCutterUnattached_AndTheMonkHasProwess()
    {
        using var game = Table();
        var cutter = Put(game, game.Alice, Cutter);
        May(game, game.Alice, false);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);

        cutter.AttachedTo.Should().BeNull();
        var monk = Monks(game.Alice).Single();
        Pt(monk).Should().Be((1, 1));

        await CastFog(game, game.Alice);

        Pt(monk).Should().Be((2, 2), "CR 702.108: the token's prowess is an ability");
    }

    [Fact]
    [Validates(Cutter, 1)]
    public async Task TheEquippedMonk_GetsPlusOneTrampleAndHaste_AndProwess()
    {
        using var game = Table();
        var cutter = Put(game, game.Alice, Cutter);
        May(game, game.Alice, true);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);

        var monk = Monks(game.Alice).Single();
        cutter.AttachedTo.Should().BeSameAs(monk);
        Pt(monk).Should().Be((2, 2));
        CombatAbilities.HasTrample(monk).Should().BeTrue();
        CombatAbilities.HasHaste(monk).Should().BeTrue();

        await CastFog(game, game.Alice);

        Pt(monk).Should().Be((3, 3));
    }

    [Fact]
    [Validates(Cutter, 3)]
    public async Task Equip_MovesTheBoost_WhichEndsAsTheCutterLeaves_AndHoldsInAFork()
    {
        using var game = Table();
        var bears = Put(game, game.Alice, Bears);
        var cutter = Put(game, game.Alice, Cutter);
        May(game, game.Alice, true);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);
        var monk = Monks(game.Alice).Single();
        Pt(bears).Should().Be((2, 2));

        game.AddMana(game.Alice, "1R");
        (await game.ActivateAsync(game.Alice, Equip(cutter), bears)).Should().BeTrue();
        await game.ResolveAsync();

        cutter.AttachedTo.Should().BeSameAs(bears);
        Pt(bears).Should().Be((3, 3));
        CombatAbilities.HasTrample(bears).Should().BeTrue();
        CombatAbilities.HasHaste(bears).Should().BeTrue();
        Pt(monk).Should().Be((1, 1), "the boost went with the Cutter");
        CombatAbilities.HasTrample(monk).Should().BeFalse();

        var fork = Fork(game);
        var copied = (Creature)fork.State.CardMap[bears.InstanceId];
        Pt(copied).Should().Be((3, 3));

        game.Leave(cutter, ZoneType.Graveyard);

        Pt(bears).Should().Be((2, 2));
        CombatAbilities.HasTrample(bears).Should().BeFalse();
        Pt(copied).Should().Be((3, 3), "the fork's Cutter did not leave");
    }

    [Theory] // CR 400.7: the Cutter that left is not the one that would attach. The case that stays gone is a regression guard.
    [InlineData(true)]
    [InlineData(false)]
    public async Task Flurry_TheCutterLeftBeforeResolution_TheMonkStaysUnequipped(bool returns)
    {
        using var game = Table();
        var cutter = Put(game, game.Alice, Cutter);
        await CastFog(game, game.Alice);
        var second = game.Place(game.Alice, Fog, ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, second)).Should().BeTrue();
        game.Leave(cutter, ZoneType.Exile);
        if (returns)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(cutter, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        await game.ResolveAsync();

        Monks(game.Alice).Should().ContainSingle();
        cutter.AttachedTo.Should().BeNull();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty("there is nothing to attach");
    }

    [Fact] // CR 109.5: "you" is the Cutter's controller, and their spells.
    public async Task Flurry_FollowsAControlChange()
    {
        using var game = Table();
        var (alice, bob) = (game.Alice, game.Bob);
        var cutter = Put(game, alice, Cutter);
        await CastFog(game, bob);
        game.Script(bob).QueueTargets([cutter]);
        game.Enter(bob, "Zealous Conscripts");
        await game.ResolveAsync();
        cutter.Controller.Should().BeSameAs(bob);
        May(game, bob, true);

        await CastFog(game, alice);
        await CastFog(game, alice);
        Monks(alice).Should().BeEmpty("Alice no longer controls it");
        Monks(bob).Should().BeEmpty("Alice's spells are not Bob's");
        await CastFog(game, bob);

        Monks(bob).Should().ContainSingle("Bob's second spell, his first cast before he took it");
        cutter.AttachedTo.Should().BeSameAs(Monks(bob).Single());
    }

    [Fact] // CR 614.1a, 701.3: with more than one Monk the controller chooses.
    public async Task Flurry_WithDoubledMonks_TheControllerChoosesWhichOneIsEquipped()
    {
        using var game = Table();
        var cutter = Put(game, game.Alice, Cutter);
        Put(game, game.Alice, "Anointed Procession");
        May(game, game.Alice, true);
        ICard? offered = null;
        game.Script(game.Alice).QueueFromBattlefield(candidates =>
        {
            candidates.Should().HaveCount(2);
            return offered = candidates[1];
        });
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);

        Monks(game.Alice).Should().HaveCount(2);
        offered.Should().NotBeNull();
        cutter.AttachedTo.Should().BeSameAs(offered);
    }

    // ── Token keywords (CR 111.4, 702.108) ──────────────────────────────

    [Fact]
    public async Task AMonasteryMentorToken_HasProwess()
    {
        using var game = Table();
        Put(game, game.Alice, "Monastery Mentor");
        await CastFog(game, game.Alice);
        var monk = Monks(game.Alice).Single();
        Pt(monk).Should().Be((1, 1));

        await CastFog(game, game.Alice);

        Pt(monk).Should().Be((2, 2));
    }

    [Fact] // CR 707.2, a copy of the token has prowess once.
    public async Task ACopyOfAMonkToken_PumpsOnce()
    {
        using var game = Table();
        Put(game, game.Alice, Cutter);
        May(game, game.Alice, false);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);
        var monk = Monks(game.Alice).Single();
        await Cast(game, game.Alice, "Cackling Counterpart", "1UU", monk);
        var copy = Monks(game.Alice).Single(m => !ReferenceEquals(m, monk));
        ProwessTriggers(copy).Should().Be(1);

        await CastFog(game, game.Alice);

        Pt(copy).Should().Be((2, 2));
    }

    [Fact] // CR 613.1f: a token that loses all abilities loses its keyword's trigger with them.
    public async Task AMonkTokenThatLosesAllAbilities_DoesNotPump()
    {
        using var game = Table();
        Put(game, game.Alice, Cutter);
        May(game, game.Alice, false);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);
        var monk = Monks(game.Alice).Single();
        monk.ActiveEffects!.Register(Majik.Core.Effects.AbilityEffects.LoseAll(monk));

        await CastFog(game, game.Alice);

        Pt(monk).Should().Be((1, 1));
    }

    // ── Ledger Shredder ─────────────────────────────────────────────────

    [Fact] // Regression guard: any player's second spell, their own count.
    public async Task LedgerShredder_ConnivesOnEachPlayersSecondSpell_AtThreeSeats()
    {
        using var game = Table();
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        var shredder = Put(game, alice, "Ledger Shredder");
        foreach (var _ in new[] { bob, carol })
        {
            var discard = game.Place(alice, Bears, ZoneType.Hand);
            game.Script(alice).QueueFromHand(discard);
        }

        await CastFog(game, bob);
        await CastFog(game, carol);
        shredder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "a first spell each");
        await CastFog(game, bob);
        shredder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        await CastFog(game, carol);
        shredder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        await CastFog(game, carol);
        shredder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2, "a third spell");
    }

    // ── Replay ──────────────────────────────────────────────────────────

    [Fact]
    public async Task FlurryTurns_ReplayFromTheSavedCommands_ToTheSameGame()
    {
        // Every card Alice can ever draw is a Fog. The game is driven through SubmitAsync
        // alone, so the saved commands are everything that happened to it.
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Cutter, "Forest", "Forest", "Forest", "Forest"],
                Library: Enumerable.Repeat(Fog, 30).ToArray(), Wastes: 0),
            new Seat(), new Seat()).Facade;

        using var original = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 6, rng: new GameRandom(1), ct: stop.Token);

        // Alice's second spell on her own turn, on Bob's and on her next one.
        GameSnapshot snapshot;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var turn = original.GetState().TurnNumber;
            var myPriority = prompt.PlayerId == original.Alice.Id && prompt.LegalActions is not null
                && original.LiveStack.Count == 0;
            var fog = myPriority && turn is 1 or 2 or 4 && original.Alice.SpellsCastThisTurn < 2
                ? original.Alice.Zones.Hand.GetCards().FirstOrDefault(card =>
                    prompt.LegalActions!.CastableCardIds.Contains(card.InstanceId))
                : null;
            if (myPriority && turn == 4 && original.Alice.SpellsCastThisTurn == 2)
            {
                snapshot = original.SaveSnapshot();
                break;
            }

            var command = fog is not null ? LiveTable.Cast(fog) : Plain(original, prompt);
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var expected = Board(original);
        var monks = Monks(original.Alice).Select(monk => Pt(monk)).Order().ToArray();
        // Three Monks, the newest equipped (2/2 before its own pumps), the two
        // older ones pumped twice this turn by prowess.
        monks.Should().Equal((2, 2), (3, 3), (3, 3));
        await stop.CancelAsync();

        using var replay = await GameFacade.FromSnapshot(snapshot, Position).WaitAsync(HangGuard.Bound);

        Board(replay).Should().Be(expected);
        Monks(replay.Alice).Select(monk => Pt(monk)).Order().Should().Equal(monks);
        replay.Alice.SpellsCastThisTurn.Should().Be(2);

        static GameCommand Plain(GameFacade facade, PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))) return new DeclareAttackersCommand([]);
            // "You may attach this Equipment to it."
            if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) return new ChooseYesNoCommand(true);
            if (prompt.ChoiceView is { Kind: "YesNo" } may) return new ChoiceCommand(may.Kind, [], YesNo: true);
            return SnapshotReplayTests.NextCommand(facade, prompt);
        }

        // Ids differ between two builds: strip them, and order the unordered zones.
        static string Board(GameFacade facade) => string.Join('\n',
            Regex.Replace(StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount), "#[0-9a-f]{6}", "")
                .Split('\n').Select(line => line.TrimEnd('\r'))
                .Select(line => line.StartsWith("  Hand: ", StringComparison.Ordinal)
                        || line.StartsWith("  Battlefield: ", StringComparison.Ordinal)
                    ? line[..(line.IndexOf(':') + 2)]
                        + string.Join(", ", line[(line.IndexOf(':') + 2)..].Split(", ").Order(StringComparer.Ordinal))
                    : line));
    }

    // ── Arclight Phoenix ────────────────────────────────────────────────

    [Fact] // CR 500.1: a fork counts its own turns.
    public async Task ArclightPhoenix_InAForksNextTurn_HasCountedNothing()
    {
        using var game = Table();
        var phoenix = game.Place(game.Alice, "Arclight Phoenix", ZoneType.Graveyard);
        var later = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, Fog, ZoneType.Hand)).ToArray();
        for (var i = 0; i < 3; i++) await CastFog(game, game.Alice);

        var fork = Fork(game, new ScriptedAgent { PlainAnswers = true });
        var alice = fork.State.PlayerFor(game.Alice);
        var copy = fork.State.CardMap[phoenix.InstanceId];
        using (fork.Driver.Open())
        {
            await fork.Driver.RunTurnAsync(fork.State.PlayerFor(game.Bob), 2);
            await fork.Driver.RunTurnAsync(alice, 3);
            copy.Zone.Should().Be(ZoneType.Graveyard, "the three spells were cast two turns ago");

            fork.Driver.SetPosition(alice, 3, StepStateType.PreCombatMain);
            foreach (var fog in later) await CastIn(fork, alice, fog);
            await ToCombat(fork);
        }

        copy.Zone.Should().Be(ZoneType.Battlefield, "the fork counts its own three");
        phoenix.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact] // CR 603.2, 603.4: the spells cast before the copy was made count there.
    public async Task ArclightPhoenix_InAForkAfterTwoSpells_ReturnsOnTheThird()
    {
        using var game = Table();
        var phoenix = game.Place(game.Alice, "Arclight Phoenix", ZoneType.Graveyard);
        var third = game.Place(game.Alice, Fog, ZoneType.Hand);
        for (var i = 0; i < 2; i++) await CastFog(game, game.Alice);

        var fork = Fork(game, new ScriptedAgent { PlainAnswers = true });
        var alice = fork.State.PlayerFor(game.Alice);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            await CastIn(fork, alice, third);
            await ToCombat(fork);
        }

        fork.State.CardMap[phoenix.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        phoenix.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact] // CR 603.2: the copied ability triggers in the copy.
    public async Task ArclightPhoenix_InAForkOfTheSameTurn_Returns()
    {
        using var game = Table();
        var phoenix = game.Place(game.Alice, "Arclight Phoenix", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) await CastFog(game, game.Alice);

        var fork = Fork(game);
        var copy = fork.State.CardMap[phoenix.InstanceId];
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(fork.State.PlayerFor(game.Alice), 1, StepStateType.PreCombatMain);
            await ToCombat(fork);
        }

        copy.Zone.Should().Be(ZoneType.Battlefield);
        phoenix.Zone.Should().Be(ZoneType.Graveyard);
    }
}
