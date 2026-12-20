using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class CreatureCastPumpInAGameTests
{
    internal const string Monument = "Rhonas's Monument";
    private const string Commander = "Ghalta, Primal Hunger";
    private const string Trample = "Trample";
    private const string Bears = "Grizzly Bears";
    private const string Myr = "Darksteel Myr";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.CreatureCastPump;

    [GeneratedRegex(@"^Whenever you cast a creature spell, target creature you control gets \+(\d+)/\+(\d+) and gains trample until end of turn\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    internal static (int Power, int Toughness) Expected(LineReading reading)
    {
        var words = Printed().Match(TriggeredLineProof.Line(reading));
        Assert.True(words.Success);
        return (int.Parse(words.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(words.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    internal static async Task Baseline(TestGame game, (int Power, int Toughness) expected, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Artifact("Cast pump fixture", "");
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        await Verify(game, game.Alice, source, expected);
    }

    internal static async Task Verify(TestGame game, Player you, Permanent source, (int Power, int Toughness) expected)
    {
        var target = Put(game, you, Bears);
        var decoy = Put(game, you, Bears);
        var foe = game.Players.First(player => player != you);
        var opposing = Put(game, foe, Bears);
        var spell = await CastAndStackTrigger(game, you, source, target, Myr, "3");
        game.Script(you).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates
            .Should().BeEquivalentTo(new object[] { target, decoy });
        spell.Zone.Should().Be(ZoneType.Stack);
        Stats(target).Should().Be((2, 2, false));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
        spell.Zone.Should().Be(ZoneType.Stack);
        Stats(target).Should().Be((2 + expected.Power, 2 + expected.Toughness, true));
        Stats(decoy).Should().Be((2, 2, false));
        Stats(opposing).Should().Be((2, 2, false));
        await game.ResolveAsync();
        Stats(spell).Should().Be((0, 1, false));
        await game.PlayOnAsync(you, turn: 1, lastTurn: 1);
        Stats(target).Should().Be((2, 2, false));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsTheMonumentAndPaysForAGreenCreatureWithOneGreen(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Monument], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Commander, 1, IsCommander: true), new(Monument, 1), new("Forest", 98)],
            [], GameFormat.Commander, repo, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Monument, .. Enumerable.Repeat("Forest", 98)], Commanders: [Commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Monument);
        game.Services.Zones.MoveCard(source, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "3");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Definition.Should().NotBeNull();
        var target = Put(game, you, Bears);
        await CastAndStackTrigger(game, you, source, target, Bears, "G");
        await game.ResolveAsync();
        Stats(target).Should().Be((4, 4, true));
    }

    [Fact]
    public async Task GreenNoncreatureSpellsAreNotDiscountedAndDoNotTrigger()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        var target = Put(game, game.Alice, Bears);
        var spell = game.Place(game.Alice, "Rampant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        Stats(target).Should().Be((2, 2, false));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task OnlyTheControllerAtAThreeSeatTableTriggersTheMonument()
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Carol, Monument);
        game.SetTurn(game.Bob);
        var spell = game.Place(game.Bob, Bears, ZoneType.Hand);
        game.AddMana(game.Bob, "G");
        (await game.CastAsync(game.Bob, spell)).Should().BeFalse();
        game.AddMana(game.Bob, "1");
        (await game.CastAsync(game.Bob, spell)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        game.SetTurn(game.Carol);
        await Verify(game, game.Carol, source, (2, 2));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheNewControllerGetsBothAbilitiesAndTheStackedTargetIsRecheckedAfterControlLoss()
    {
        using var game = new TestGame(carol: new());
        var source = Put(game, game.Alice, Monument);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.SetTurn(game.Bob);
        var target = Put(game, game.Bob, Bears);
        var spell = await CastAndStackTrigger(game, game.Bob, source, target, Bears, "G");
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Carol));
        await game.ResolveAsync();
        target.Controller.Should().BeSameAs(game.Carol);
        Stats(target).Should().Be((2, 2, false));
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopiedMonumentHasTheSameTriggerForItsController()
    {
        using var game = new TestGame();
        var original = Put(game, game.Bob, Monument);
        var copy = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice));
        await Verify(game, game.Alice, copy, (2, 2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BecomingMindStoneSuppressesNewCastAbilitiesAndKeepsTheEarlierFiring(bool stacked)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = Put(game, you, Monument);
        var target = Put(game, you, Bears);
        var stone = Put(game, game.Bob, "Mind Stone");
        var first = await CastForTrigger(game, you, source, Bears, "G");
        if (stacked) await StackTrigger(game, you, source, target);

        var sourceRef = source.Ref;
        var copy = CopyEffects.RegisterCopy(game.Services.Effects, source, stone);
        source.GetEffectiveName().Should().Be("Mind Stone");
        source.Ref.Should().Be(sourceRef);
        source.Tap(); // The copied mana ability cannot supply the generic payment.
        if (!stacked) await StackTrigger(game, you, source, target);
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Battlefield);
        Stats(target).Should().Be((4, 4, true));

        var second = game.Place(you, Bears, ZoneType.Hand);
        game.AddMana(you, "G");
        (await game.CastAsync(you, second)).Should().BeFalse();
        second.Zone.Should().Be(ZoneType.Hand);
        game.AddMana(you, "1");
        (await game.CastAsync(you, second)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        second.Zone.Should().Be(ZoneType.Battlefield);
        Stats(target).Should().Be((4, 4, true));

        game.Services.Effects.Unregister(copy);
        await CastAndStackTrigger(game, you, source, target, Bears, "G");
        await game.ResolveAsync();
        Stats(target).Should().Be((6, 6, true));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task RemovingTheSourceAfterAnnouncementKeepsItsFiringAndChosenObject()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Monument);
        var target = Put(game, game.Alice, Bears);
        await CastAndStackTrigger(game, game.Alice, source, target, Bears, "G");
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Stats(target).Should().Be((4, 4, true));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacementOnTheCreatureEnteringDoesNotRepeatOrDelayTheCastTrigger()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Monument);
        Put(game, game.Bob, "Authority of the Consuls");
        var target = Put(game, game.Alice, Bears);
        var spell = await CastAndStackTrigger(game, game.Alice, source, target, Myr, "3");
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        Stats(target).Should().Be((4, 4, true));
        spell.Zone.Should().Be(ZoneType.Stack);
        await game.ResolveAsync();
        spell.IsTapped.Should().BeTrue();
        Stats(target).Should().Be((4, 4, true));
    }

    [Fact]
    public async Task ACreatureSpellOnTheStackCannotBeTheTriggersOnlyTarget()
    {
        using var game = new TestGame();
        Put(game, game.Alice, Monument);
        Put(game, game.Bob, Bears);
        var spell = game.Place(game.Alice, Bears, ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Battlefield);
        Stats((Permanent)spell).Should().Be((2, 2, false));
    }

    [Fact]
    public async Task AStackedTriggerKeepsItsOwnTargetsWhenTheGameForks()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, Monument);
        var target = Put(game, game.Alice, Bears);
        await CastAndStackTrigger(game, game.Alice, source, target, Myr, "3");
        var fork = SandboxGame.From(game.Players, new GameRandom(131), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var forkTarget = (Permanent)fork.State.CardMap[target.InstanceId];
        var forkTrigger = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        Assert.Same(forkTarget, Assert.Single(Assert.Single(forkTrigger.ChosenTargets)));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Stats(forkTarget).Should().Be((4, 4, true));
        Stats(target).Should().Be((2, 2, false));
        await game.ResolveAsync();
        Stats(target).Should().Be((4, 4, true));
    }

    [Theory]
    [InlineData("Whenever you cast a green creature spell, target creature you control gets +2/+2 and gains trample until end of turn.")]
    [InlineData("Whenever you cast a creature spell, target creature gets +2/+2 and gains trample until end of turn.")]
    [InlineData("Whenever you cast a creature spell, target creature you control gets +2/+2 and gains flying until end of turn.")]
    [InlineData("Whenever you cast a creature spell, target creature you control gets +2/+2 and gains trample until end of combat.")]
    [InlineData("Station\n3+ | Whenever you cast a creature spell, target creature you control gets +2/+2 and gains trample until end of turn.")]
    public void ThePartitionLeavesOtherEventsTargetsKeywordsDurationsAndScopesUnclaimed(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = text };
        var family = new TriggeredLineFamily();
        PrintedLines.Of(card).Where(line => line.Number > 0)
            .Should().NotContain(line => family.Read(card, line.RecordText) != null);
    }

    internal static (int Power, int Toughness, bool Trample) Stats(Permanent card) =>
        (card.GetEffectivePower(), card.GetEffectiveToughness(), card.HasEffectiveKeyword(Trample));

    private static Permanent Put(TestGame game, Player you, string name) => (Permanent)game.Place(you, name);

    private static async Task<Permanent> CastAndStackTrigger(TestGame game, Player you, Permanent source, Permanent target,
        string name, string mana)
    {
        var spell = await CastForTrigger(game, you, source, name, mana);
        await StackTrigger(game, you, source, target);
        return spell;
    }

    private static async Task<Permanent> CastForTrigger(TestGame game, Player you, Permanent source, string name, string mana)
    {
        var spell = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        trigger.SourceObject.Should().Be(source.Ref);
        trigger.Controller.Should().BeSameAs(you);
        return spell;
    }

    private static async Task StackTrigger(TestGame game, Player you, Permanent source, Permanent target)
    {
        game.Script(you).QueueTargets([target]);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(you));
        var stacked = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        stacked.SourceObject.Should().Be(source.Ref);
        Assert.Same(target, Assert.Single(Assert.Single(stacked.ChosenTargets)));
    }
}
