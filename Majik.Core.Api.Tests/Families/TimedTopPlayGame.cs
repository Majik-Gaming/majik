using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TimedTopPlayGame
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLandFromAbbotCanOnlyUseItsControllersRemainingLandDrop(bool usedLandDrop)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        if (usedLandDrop)
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, "Mountain", ZoneType.Hand))));
        var forest = game.Place(you, "Forest", ZoneType.Library);
        var abbot = game.Place(you, "Abbot of Keral Keep", ZoneType.Hand);
        game.AddMana(you, "1R");
        Assert.True(await game.CastAsync(you, abbot));
        await game.ResolveAsync();
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, forest.Zone);
        Assert.Same(you, forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.False(await game.ActAsync(game.Bob, new PriorityAction.PlayLand(forest)));
        Assert.Equal(!usedLandDrop, await game.ActAsync(you, new PriorityAction.PlayLand(forest)));
    }

    [Fact]
    public async Task AerialCaravanOpensItsWindowAfterPaying()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var forest = game.Place(you, "Forest", ZoneType.Library);
        var ability = Assert.Single(caravan.Abilities.OfType<ActivatedAbility>());
        game.AddMana(you, "1U");
        Assert.False(await game.ActivateAsync(you, ability));
        game.AddMana(you, "U");
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Same(you, forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(forest)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothAgentsChooseAnExiledLandTheyCanPlayAndUseItBeforeTheLandInHand(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var abilityDef = new ActivatedAbilityDef(default, default,
            new EffectDef.ExileTopForPlay(2) { ChooseOne = true }, TimingDef.AnyTime);
        var source = game.Place(you, (Card)DefinitionBuild.Build(
            CardDefinition.Artifact("Timed Play Fixture", "").WithAbility(abilityDef).Build(), you));
        var hand = game.Place(you, "Swamp", ZoneType.Hand);
        var vision = game.Place(you, "Ancestral Vision", ZoneType.Library);
        var land = game.Place(you, "Forest", ZoneType.Library);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.End);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), ability));
        game.SetTurn(you, StepStateType.PreCombatMain);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack,
            player => player == you ? bot : game.Script(player), game.Context(you));

        Assert.Null(vision.RuntimeExileCastAllowedCaster);
        Assert.Same(you, land.RuntimeExileLandPlayAllowedPlayer);
        var play = Assert.IsType<PriorityAction.PlayLand>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(land, play.Land);
        Assert.True(await game.ActAsync(you, play));
        Assert.Equal(ZoneType.Hand, hand.Zone);
    }

    internal static async Task PlayExileAndExtraLand(string name, string exile, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var first = game.Place(you, "Mountain", ZoneType.Hand);
        var extra = game.Place(you, "Forest", ZoneType.Library);
        for (var i = 0; i < 4; i++) game.Place(you, "Memnite", ZoneType.Library);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(first)));
        var check = new TimedTopPlayObserver(game, you, exile).Watch();
        await ScenarioKit.Cast(game, you, name, "3RG");
        await game.ResolveAsync();
        check(1);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(extra)));
        Assert.False(await game.ActAsync(you,
            new PriorityAction.PlayLand(game.Place(you, "Forest", ZoneType.Hand))));
    }

    internal static async Task PlayJoinedSpell(string name, string first, string exile, int seats)
    {
        var returns = first.StartsWith("Return up to one target artifact or enchantment", StringComparison.Ordinal);
        foreach (var loseTarget in new[] { false, true })
        {
            using var table = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var you = game.Alice;
            LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);
            var target = returns ? game.Place(you, "Memnite", ZoneType.Graveyard)
                : game.Place(you, "Grizzly Bears", ZoneType.Battlefield);
            var observed = false;
            var returned = false;
            game.Services.EventBus.Subscribe<CardMovedEvent>(m =>
            {
                if (m.FromZone == ZoneType.Graveyard && m.ToZone == ZoneType.Battlefield
                    && m.ArrivedCard.InstanceId == target.InstanceId) returned = true;
                if (m.FromZone != ZoneType.Library || m.ToZone != ZoneType.Exile) return;
                observed = returns ? returned
                    : target is Permanent creature && creature.GetEffectivePower() == 5 && creature.GetEffectiveToughness() == 3
                        && CombatAbilities.HasKeyword(creature, "Haste");
            });
            var observer = new TimedTopPlayObserver(game, you, exile);
            var check = observer.Watch();
            game.AddMana(you, FaceCast.PoolMana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
            Assert.True(await game.CastAsync(you, game.Place(you, name, ZoneType.Hand), target));
            if (loseTarget)
                await game.Services.Zones.MoveCardToAsync(target, ZoneType.Exile,
                    new ResolutionContext(you, null, game.Context(you), []));
            await game.ResolveAsync();
            Assert.Equal(!loseTarget, observed);
            check(loseTarget ? 0 : 1);
        }
    }

    [Theory]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-cast", "When you cast this spell")]
    [InlineData("each-step", "At the beginning of each combat")]
    public Task ControllerOnlyInstructionWorksAcrossEvents(string on, string head) =>
        new TriggerProductInAGameTests().EachEventMakesTheInstructionHappenOnce(on, head,
            "exile-top-choose-play", TimedTopPlayInstructionGame.Example);

    [Fact]
    public async Task AReplacementThatExilesTheSameCardDoesNotGrantPermission()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var spell = game.Place(game.Alice, "Reckless Impulse", ZoneType.Hand);
        var zones = game.Services.Zones;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == forest && move.ToZone == ZoneType.Exile, (_, _) => null,
            async (_, _, context) =>
            {
                await zones.MoveCardToAsync(forest, ZoneType.Exile, context);
                return null;
            }, oneShot: true)
        {
            ExistingMoveContributionClaim = (_, card) => card == forest,
        });

        game.AddMana(game.Alice, "1R");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, forest.Zone);
        Assert.Null(forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest)));
    }
}
