using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalDiscardDrawInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderCastsBothCardsAndDistinguishesTheDiscountFromTheTrigger(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Monument, Reunion], repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ["Island", "Mountain", "Forest", "Swamp"], Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var foe = game.Players[0];
        await Cast(game, you, Monument, "3");
        await game.ResolveAsync();
        var monument = you.Zones.Battlefield.CardsView.Single(card => card.Name == Monument);

        var red = game.Place(you, "Goblin Piker", ZoneType.Hand);
        game.AddMana(you, "R");
        (await game.CastAsync(you, red)).Should().BeTrue("the generic part of the red creature's cost was reduced");
        you.ManaPool.Total.Should().Be(0);
        await PayAndCheck(game, you, monument, 1);
        var earlyDraw = Assert.Single(you.Zones.Hand.CardsView);

        var green = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(you, "G");
        (await game.CastAsync(you, green)).Should().BeFalse("the green creature keeps its generic cost");
        game.AddMana(you, "1");
        (await game.CastAsync(you, green)).Should().BeTrue();
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();

        var excluded = game.Record<TriggeredAbilityTriggeredEvent>();
        await Cast(game, foe, "Goblin Piker", "1R");
        await game.ResolveAsync();
        await Cast(game, you, "Sol Ring", "1");
        await game.ResolveAsync();
        excluded.Should().NotContain(firing => firing.Ability.Source == monument);

        var discard = game.Place(you, "Forest", ZoneType.Hand);
        var firstDraw = you.Zones.Library.CardsView.Take(2).ToArray();
        ChooseDiscard(game, you, discard);
        await Cast(game, you, Reunion, "1R");
        await game.ResolveAsync();
        discard.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Hand.CardsView.Should().BeEquivalentTo(firstDraw.Append(earlyDraw));
        var reunion = (Permanent)you.Zones.Battlefield.CardsView.Single(card => card.Name == Reunion);
        game.AddMana(you, "1");
        (await game.ActivateAsync(you, reunion.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        ((Permanent)green).HasEffectiveKeyword("Haste").Should().BeTrue();

    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheOldFiringPaysFromTheRightHandThroughTwoForks(bool reunion, bool stackFirst)
    {
        using var game = new TestGame(carol: new(Deck: ["Island", "Mountain"]));
        var actor = game.Carol;
        var source = await Fire(game, actor, reunion);
        var original = source.Ref;
        var discard = game.Place(actor, "Swamp", ZoneType.Hand);
        if (!reunion)
            Fx.Counter(game.Services.Stack, Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top));
        if (stackFirst)
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(actor,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        ScenarioKit.Leave(game, source);

        var parent = Fork(game.Game);
        var child = Fork(parent.Game.Game);
        foreach (var (fork, script) in new[] { child, parent })
        {
            Assert.True(fork.State.IsComplete);
            var controller = fork.Game.Players.Single(player => player.Id == actor.Id);
            var firing = stackFirst ? Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top)
                : Assert.IsType<TriggeredAbility>(Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(original, firing.SourceObject);
            Assert.Same(controller, firing.Controller);
            var oldCard = Assert.Single(controller.Zones.Hand.CardsView);
            script.QueueYesNo(true);
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Graveyard, oldCard.Zone);
            Assert.Equal(reunion ? 2 : 1, controller.Zones.Hand.Count);
            Assert.Equal(ZoneType.Hand, discard.Zone);
        }

        ChooseDiscard(game, actor, discard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, discard.Zone);

        (SandboxGame Game, ScriptedAgent Script) Fork(Majik.Core.Game.Game from)
        {
            ScriptedAgent? chooser = null;
            var fork = SandboxGame.From(from.Players, new GameRandom(1), player =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == actor.Id) chooser = script;
                return script;
            }, stackFirst ? from.Services.Stack : null, from.Services.TurnState, EmbeddedCardRepository.Shared);
            return (fork, chooser!);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(HasteFamily, Scenario.ControlChange)]
    [ProvesFamily(HasteFamily, Scenario.ThreeSeats)]
    [ProvesFamily(HasteFamily, Scenario.Copy)]
    [ProvesFamily(HasteFamily, Scenario.LastKnownInformation)]
    public async Task AStolenOrCopiedReunionGrantsHasteToTheControllersCreaturesAtResolution(bool copy)
    {
        using var game = new TestGame(carol: new(Deck: ["Island"]));
        var you = game.Carol;
        var original = (Permanent)game.Place(game.Alice, Reunion);
        var source = copy ? TokenFactory.CreateCopies(original, you, zones: game.Services.Zones).Single() : original;
        if (!copy) game.Services.Effects.Register(ControlEffects.Gain(source, you));
        var stayed = (Permanent)game.Place(you, "Grizzly Bears");
        var gained = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var lost = (Permanent)game.Place(you, "Grizzly Bears");
        var artifact = (Permanent)game.Place(you, "Darksteel Relic");
        game.SetTurn(you);
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        (await game.ActivateAsync(you, ability)).Should().BeFalse();
        game.AddMana(you, "1");
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(gained, you));
        game.Services.Effects.Register(ControlEffects.Gain(lost, game.Bob));
        await game.ResolveAsync();

        stayed.HasEffectiveKeyword("Haste").Should().BeTrue();
        gained.HasEffectiveKeyword("Haste").Should().BeTrue();
        lost.HasEffectiveKeyword("Haste").Should().BeFalse();
        artifact.HasEffectiveKeyword("Haste").Should().BeFalse();
        ((Permanent)game.Place(you, "Grizzly Bears")).HasEffectiveKeyword("Haste").Should().BeFalse();
        await game.RunTurnAsync(you);
        stayed.HasEffectiveKeyword("Haste").Should().BeFalse();
        gained.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(HasteFamily, Scenario.Replacement)]
    public async Task AReplacementCanExileReunionAsItPaysForHaste()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Reunion);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, source) && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(HasteFamily, Scenario.Baseline)]
    public async Task ThePrintedHasteReadingPaysAndGrantsToTheCurrentGroup()
    {
        var proof = ProofRunner.For(new SacrificeForCreatureHasteProof());
        var reading = Assert.Single(proof.Cases);
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading).Cast<LineReading>())
            (await proof.Kills(reading, mutant)).Should().BeTrue(mutant.Parameters);
    }
}

public sealed class SacrificeForCreatureHasteProof : WholeLineProof<SacrificeForCreatureHasteFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Haste fixture", TypeLine = "Enchantment", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Enchantment("Haste fixture", "");
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        scene.Facts["source"] = source;
        scene.Facts["creature"] = creature;
        game.AddMana(game.Alice, "1");
        if (source.Abilities.OfType<IActivatedAbility>().SingleOrDefault() is { } ability)
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        ((Permanent)scene.Facts["source"]!).Zone.Should().Be(ZoneType.Graveyard);
        ((Permanent)scene.Facts["creature"]!).HasEffectiveKeyword("Haste").Should().BeTrue();
        scene.Game.Alice.ManaPool.Total.Should().Be(0);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "{2};haste" };
        yield return node with { Parameters = "{1};vigilance" };
    }
}
