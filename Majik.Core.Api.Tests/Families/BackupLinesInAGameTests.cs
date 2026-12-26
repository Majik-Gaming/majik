using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Backup (CR 702.165): when the creature enters, N +1/+1 counters go on a target creature, and if that is
/// another creature it also gains the non-backup abilities printed below the backup line until end of turn.
/// Each claimed card is played on itself and on another creature, and what it grants is used in a real game.
/// The printed numbers and abilities here are read off the cards, not off the family.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("backup")]
[CatalogOwner(typeof(BackupFamily))]
public sealed partial class BackupLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    private const string Aeronaut = "Golden-Scale Aeronaut";
    private const string Sentinel = "Sigiled Sentinel";
    private const string Mauler = "Gloomfang Mauler";
    private const string Bears = "Grizzly Bears";

    private static readonly IReadOnlyDictionary<string, (int Count, string[] Granted)> Printed =
        new Dictionary<string, (int, string[])>(StringComparer.Ordinal)
        {
            ["Boon-Bringer Valkyrie"] = (1, ["Flying", "First strike", "Lifelink"]),
            ["Consuming Aetherborn"] = (1, ["Lifelink"]),
            ["Cragsmasher Yeti"] = (2, ["Trample"]),
            ["Fearless Skald"] = (1, ["Double strike"]),
            [Mauler] = (2, ["Menace"]),
            [Aeronaut] = (1, ["Flying"]),
            ["Redcap Heelslasher"] = (1, ["First strike"]),
            ["Saiba Cryptomancer"] = (1, ["Hexproof"]),
            ["Serpent-Blade Assailant"] = (1, ["Deathtouch"]),
            [Sentinel] = (1, ["Vigilance"]),
        };

    private static readonly string[] Keywords =
        ["Flying", "First strike", "Double strike", "Deathtouch", "Lifelink", "Trample", "Vigilance", "Menace", "Hexproof", "Flash"];

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Printed.Keys.Order(StringComparer.Ordinal)) data.Add(name);
        return data;
    }

    [Fact]
    public void TheFamilyClaimsExactlyTheTenCards() =>
        FamilyRegistry.LineFamily("backup").PlayedCards().Order(StringComparer.Ordinal)
            .Should().Equal(Printed.Keys.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheTenCardsPassTheDeckGate(int seats) =>
        CardPlayability.RefusedIn(Printed.Keys.ToArray(), EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task OnItself_GetsTheCountersAndNothingTwice(string name)
    {
        var (count, _) = Printed[name];
        using var game = NewGame();
        var bearer = (Permanent)game.Enter(game.Alice, name);
        var abilities = bearer.Abilities.Count;
        var had = KeywordsOf(bearer);
        game.Script(game.Alice).QueueTargets([bearer]);

        await game.ResolveAsync();

        Plus(bearer).Should().Be(count);
        KeywordsOf(bearer).Should().BeEquivalentTo(had);
        bearer.Abilities.Count.Should().Be(abilities, "a creature that backs itself up gains nothing");
        game.Services.Stack.Count.Should().Be(0);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task OnAnother_GivesTheCountersAndEveryLowerAbilityUntilEndOfTurn(string name)
    {
        var (count, granted) = Printed[name];
        using var game = NewGame();
        var bears = Other(game, game.Alice, Bears);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueueTargets([bears]);
        var stacked = 0;
        AtPriority(game, () => stacked = game.Services.Stack.Count);

        await game.ResolveAsync();

        stacked.Should().Be(1, "one backup instance is one triggered ability");
        Plus(bears).Should().Be(count);
        Plus(bearer).Should().Be(0);
        KeywordsOf(bears).Should().BeEquivalentTo(granted);

        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);
        await game.RunTurnAsync(game.Alice, turn: 2);

        KeywordsOf(bears).Should().BeEmpty("the abilities are gained until end of turn (CR 514.2)");
        Plus(bears).Should().Be(count, "counters stay");
    }

    // ── What is granted works (CR 702) ──────────────────────────────────

    [Fact]
    public async Task GrantedFlying_FirstStrike_AndLifelink_AllWorkOnTheRecipient()
    {
        using var game = NewGame();
        var bears = BackUp(game, "Boon-Bringer Valkyrie");
        var giant = Other(game, game.Bob, "Hill Giant");

        var fought = await Fight(game, game.Alice, [bears], (giant, bears));

        fought.AcknowledgeRefusal<Majik.Core.Decisions.DeclareBlockers>(game.Bob,
            "Hill Giant can't block Grizzly Bears: attacker has flying; blocker lacks flying or reach (CR 509.1b).");
        fought.Blocks.Should().BeEmpty("the Bears fly");
        fought.DealtBy(bears, game.Bob).Should().Be(3);
        game.Alice.LifeTotal.Should().Be(23, "lifelink");
    }

    [Theory]
    [InlineData("Redcap Heelslasher")]
    [InlineData("Boon-Bringer Valkyrie")]
    public async Task GrantedFirstStrike_KillsTheBlockerBeforeItStrikes(string name)
    {
        using var game = NewGame();
        var bears = BackUp(game, name);
        var blocker = Other(game, game.Bob, name == "Redcap Heelslasher" ? "Hill Giant" : "Giant Spider");

        var fought = await Fight(game, game.Alice, [bears], (blocker, bears));

        fought.DealtBy(bears, blocker).Should().Be(3);
        fought.Damage.Should().NotContain(d => ReferenceEquals(d.Source, blocker) && name == "Redcap Heelslasher");
    }

    [Fact]
    public async Task GrantedDoubleStrike_HitsTwice()
    {
        using var game = NewGame();
        var bears = BackUp(game, "Fearless Skald");

        var fought = await Fight(game, game.Alice, [bears]);

        fought.Damage.Where(d => ReferenceEquals(d.Source, bears)).Select(d => d.Amount).Should().Equal(3, 3);
    }

    [Fact]
    public async Task GrantedLifelink_GainsLife()
    {
        using var game = NewGame();
        var bears = BackUp(game, "Consuming Aetherborn");

        await Fight(game, game.Alice, [bears]);

        game.Alice.LifeTotal.Should().Be(23);
    }

    [Fact]
    public async Task GrantedTrample_PassesTheExcessToThePlayer()
    {
        using var game = NewGame();
        var bears = BackUp(game, "Cragsmasher Yeti");
        var memnite = Other(game, game.Bob, "Memnite");

        var fought = await Fight(game, game.Alice, [bears], (memnite, bears));

        fought.DealtBy(bears, memnite).Should().Be(1);
        fought.DealtBy(bears, game.Bob).Should().Be(3);
    }

    [Fact]
    public async Task GrantedMenace_CannotBeBlockedByOne()
    {
        using var game = NewGame();
        var bears = BackUp(game, Mauler);
        var memnite = Other(game, game.Bob, "Memnite");

        var fought = await Fight(game, game.Alice, [bears], (memnite, bears));

        fought.AcknowledgeRefusal<Majik.Core.Decisions.DeclareBlockers>(game.Bob,
            "Grizzly Bears can't be blocked except by 2 or more creatures (CR 509.1b).");
        fought.Blocks.Should().BeEmpty();
        fought.DealtBy(bears, game.Bob).Should().Be(4);
    }

    [Fact]
    public async Task GrantedDeathtouch_DestroysTheWall()
    {
        using var game = NewGame();
        var bears = BackUp(game, "Serpent-Blade Assailant");
        var wall = Other(game, game.Bob, "Wall of Stone");

        await Fight(game, game.Alice, [bears], (wall, bears));

        wall.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task GrantedVigilance_AttackingDoesNotTap()
    {
        using var game = NewGame();
        var bears = BackUp(game, Sentinel);

        var fought = await Fight(game, game.Alice, [bears]);

        fought.Attacked(bears).Should().BeTrue();
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task GrantedHexproof_StopsTheOpponentButNotItsController_AndFlashIsNotGranted()
    {
        using var game = NewGame();
        var bears = Other(game, game.Alice, Bears);
        game.Enter(game.Alice, "Saiba Cryptomancer");
        game.Script(game.Alice).QueueTargets([bears]);
        await game.ResolveAsync();
        KeywordsOf(bears).Should().Equal("Hexproof");

        Targets(game, game.Bob, "Lightning Bolt").Should().NotContain(bears, "hexproof (CR 702.11b)");
        Targets(game, game.Alice, "Giant Growth").Should().Contain(bears);
    }

    [Fact]
    public async Task ACreatureOfAThirdPlayerIsALegalTarget()
    {
        using var game = new TestGame(carol: new TestSeat());
        var bears = Other(game, game.Carol, Bears);
        game.Enter(game.Alice, Aeronaut);
        game.Script(game.Alice).QueueTargets([bears]);

        await game.ResolveAsync();

        Plus(bears).Should().Be(1);
        KeywordsOf(bears).Should().Equal("Flying");
    }

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>The card enters and backs up a Grizzly Bears of its controller's that was there before.</summary>
    private static Permanent BackUp(TestGame game, string name)
    {
        var bears = Other(game, game.Alice, Bears);
        game.Enter(game.Alice, name);
        game.Script(game.Alice).QueueTargets([bears]);
        return bears;
    }

    private static IReadOnlyList<object> Targets(TestGame game, Player chooser, string spell) =>
        TargetEvaluator.Candidates(TargetSpec.Target("target permanent"), game.Context(chooser),
            new TargetChooser(chooser, game.Place(chooser, spell, ZoneType.Hand)));

    private static int Plus(Permanent card) => card.Counters.Count(CounterType.PlusOnePlusOne);

    private static string[] KeywordsOf(Permanent card) =>
        [.. Keywords.Where(k => Majik.Core.Combat.CombatAbilities.HasKeyword(card, k))];

    private static void AtPriority(TestGame game, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.PreCombatMain, _ =>
        {
            action();
            return Majik.Core.Players.Agents.PriorityAction.Pass;
        });
}
