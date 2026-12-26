using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A controller's cast returns up to one opposing nonland permanent within that spell's mana value
/// (CR 202.3, 400.3, 603.3d, 608.2b).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class CastManaValueBounceInAGameTests(ITestOutputHelper output)
{
    private const string Tyrant = "Hammerhead Tyrant";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = CastManaValueBouncePartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingReturnsAPermanentWithinTheSpellsValue(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheLineOrChangingItsWordsFailsTheProof(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.NotEmpty(mutations);
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ATokenCopyReturnsForItsOwnControllersCast() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task OnlyTheControllersCastFiresAndAStolenTargetReturnsToItsOwner()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Bob, Tyrant);
        source.ChangeController(game.Alice);
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        target.ChangeController(game.Bob);
        var requests = Choose(game, game.Alice, target);
        var bobRequests = Choose(game, game.Bob, target);

        await Cast(game, game.Bob, 2);
        game.Services.Triggers.PendingCount.Should().Be(0, "the owner no longer controls the source");
        await game.ResolveAsync();
        await Cast(game, game.Alice, 2);
        await game.ResolveAsync();

        requests.Should().ContainSingle().Which.LegalCandidates.Should().Equal(target);
        bobRequests.Should().BeEmpty();
        target.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.CardsView.Should().Contain(target);
        game.Bob.Zones.Hand.CardsView.Should().NotContain(target);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task AThirdSeatMayPickEitherOpponentsPermanentOnAnotherPlayersTurn()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Place(game.Carol, Tyrant);
        var alices = (Permanent)game.Place(game.Alice, "Hill Giant");
        var bobs = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bobs.ChangeController(game.Bob);
        var own = game.Place(game.Carol, "Grizzly Bears");
        var requests = Choose(game, game.Carol, bobs);

        await Cast(game, game.Carol, 2);
        await game.ResolveAsync();

        var request = requests.Should().ContainSingle().Which;
        request.MinTargets.Should().Be(0);
        request.MaxTargets.Should().Be(1);
        request.LegalCandidates.Should().BeEquivalentTo(new object[] { alices, bobs });
        game.Alice.Zones.Hand.CardsView.Should().Contain(bobs);
        alices.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheStackedFiringOutlivesItsSourceButNotItsTarget(bool targetBlinks)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Tyrant);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        Choose(game, game.Alice, target);
        await Cast(game, game.Alice, 2);
        await Stack(game);

        game.Leave(source, ZoneType.Graveyard);
        if (targetBlinks)
        {
            var old = target.Ref;
            game.Leave(target, ZoneType.Exile);
            await game.EnterAsync(game.Bob, target);
            target.Ref.Should().NotBe(old);
        }
        await game.ResolveAsync();

        target.Zone.Should().Be(targetBlinks ? ZoneType.Battlefield : ZoneType.Hand);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheReturnAwaitsAReplacementOfItsMove()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Tyrant);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        Choose(game, game.Alice, target);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == target && move.ToZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));

        await Cast(game, game.Alice, 2);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDeckBuiltTyrantIsAdmittedAndPlayedInPlayersGames(int seats)
    {
        CardPlayability.RefusedIn([Tyrant], Majik.Core.CardData.EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            playersGame: true);
        var player = game.Players[^1];
        game.SetTurn(player);
        var source = (Permanent)game.Place(player, Tyrant, ZoneType.Hand);
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        var requests = Choose(game, player, target);
        game.AddMana(player, "4UU");
        (await game.CastAsync(player, source)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0, "casting the Tyrant happens while it is not on the battlefield");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Flying").Should().BeTrue();

        await Cast(game, player, 2);
        await game.ResolveAsync();

        requests.Should().ContainSingle();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ChoosingNoTargetResolvesWithNoReturn()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Tyrant);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var requests = Choose(game, game.Alice, null);

        await Cast(game, game.Alice, 2);
        await game.ResolveAsync();

        requests.Should().ContainSingle().Which.LegalCandidates.Should().Equal(target);
        target.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ACounteredSpellAndItsRecastKeepTheirOwnLimitsAndChoices()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Tyrant);
        var four = (Permanent)game.Place(game.Bob, "Hill Giant");
        var two = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var requests = new List<TargetRequest>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            requests.Add(request);
            object[] pick = [request.LegalCandidates.Contains(four) ? four : two];
            return pick;
        };
        var spell = VariableSpell(game, game.Alice);
        await CastSpell(game, game.Alice, spell, 2);
        await Stack(game);
        using (game.Game.EnterScope())
        {
            var below = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
            Majik.Core.Primitives.Fx.Counter(game.Services.Stack, below);
        }
        spell.Zone.Should().Be(ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand);
        await CastSpell(game, game.Alice, spell, 1);
        await game.ResolveAsync();

        requests.Select(request => request.LegalCandidates.Count).Should().Equal(2, 1);
        four.Zone.Should().Be(ZoneType.Hand);
        two.Zone.Should().Be(ZoneType.Hand);
    }

    private static List<TargetRequest> Choose(TestGame game, Player player, object? choice)
    {
        var requests = new List<TargetRequest>();
        game.Script(player).OtherTargets = request =>
        {
            requests.Add(request);
            return choice is not null && request.LegalCandidates.Contains(choice) ? [choice] : [];
        };
        return requests;
    }

    private static Card VariableSpell(TestGame game, Player caster) => (Card)game.Place(caster, DefinitionBuild.Build(
        CardDefinition.Instant("Variable mana fixture", "{X}{X}")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build(), caster), ZoneType.Hand);

    private static async Task CastSpell(TestGame game, Player caster, Card spell, int x)
    {
        game.AddMana(caster, (2 * x).ToString(System.Globalization.CultureInfo.InvariantCulture));
        game.Script(caster).QueueX(x);
        (await game.CastAsync(caster, spell)).Should().BeTrue();
    }

    private static Task Cast(TestGame game, Player caster, int x) => CastSpell(game, caster, VariableSpell(game, caster), x);

    private static async Task Stack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (Majik.Core.Players.Agents.IPlayerAgent)game.Script(player)),
            game.Context(game.Alice));
    }

    // Bears the printed words: a four-value spell, an equal permanent, a dearer one, a land and the controller's own.
    private static async Task Verify(TestGame game, Player you, Player foe, Permanent source)
    {
        var equal = (Permanent)game.Place(foe, "Hill Giant");
        var dearer = game.Place(foe, "Air Elemental");
        var land = game.Place(foe, "Island");
        var own = game.Place(you, "Grizzly Bears");
        var requests = Choose(game, you, equal);
        var life = you.LifeTotal;
        var returnedBeforeTheSpell = false;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == equal && move.ToZone == ZoneType.Hand) returnedBeforeTheSpell = you.LifeTotal == life;
        });

        await Cast(game, you, 2);
        await game.ResolveAsync();

        var request = requests.Should().ContainSingle().Which;
        request.MinTargets.Should().Be(0);
        request.MaxTargets.Should().Be(1);
        request.LegalCandidates.Should().Equal(equal);
        equal.Zone.Should().Be(ZoneType.Hand);
        foe.Zones.Hand.CardsView.Should().Contain(equal);
        returnedBeforeTheSpell.Should().BeTrue();
        dearer.Zone.Should().Be(ZoneType.Battlefield);
        land.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
        source.Zone.Should().Be(ZoneType.Battlefield);
        you.LifeTotal.Should().Be(life + 1);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture Source", "", 6, 6);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, game.Alice, game.Bob, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("up to one target", "target", StringComparison.Ordinal);
            yield return line.Replace("nonland permanent", "permanent", StringComparison.Ordinal);
            yield return line.Replace("an opponent controls", "you control", StringComparison.Ordinal);
            yield return line.Replace("less than or equal to", "equal to", StringComparison.Ordinal);
            yield return line.Replace("you cast", "an opponent casts", StringComparison.Ordinal);
            yield return line.Replace("a spell", "a creature spell", StringComparison.Ordinal);
            yield return line.Replace("its owner's", "your", StringComparison.Ordinal);
        }
    }
}
