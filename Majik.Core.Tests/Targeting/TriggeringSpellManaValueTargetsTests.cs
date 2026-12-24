using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tests.Helpers;
using Majik.Core.ValueObjects;
using Majik.Core.Tests.Multiplayer;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Targeting;

public sealed class TriggeringSpellManaValueTargetsTests
{
    private static TargetSpec Targets => TargetSpec.OpposingNonlandPermanentWithinCastManaValue;

    [Theory]
    [InlineData("legal", ZoneType.Hand)]
    [InlineData("declined", ZoneType.Battlefield)]
    [InlineData("above limit", ZoneType.Battlefield)]
    [InlineData("blinked", ZoneType.Battlefield)]
    public async Task AReturnEffectUsesTheBoundedTargetAndItsOwner(string choice, ZoneType destination)
    {
        using var game = new TestGame(carol: new());
        var payer = game.Alice;
        game.SetTurn(payer);
        PlaceBearer(game, payer, new EffectDef.ReturnToOwnersHand(new Affected.Target(0)));
        var target = (Permanent)game.Place(game.Carol, "Hill Giant");
        target.ChangeController(game.Bob);
        var higher = (Permanent)game.Place(game.Bob, "Air Elemental");
        var offer = new TargetOffer(choice switch
        {
            "declined" => null,
            "above limit" => higher,
            _ => target,
        });

        await CastDoubleX(game, payer, 2);
        await Announce(game, payer, offer);

        Assert.Same(target, Assert.Single(Assert.Single(offer.Requests).LegalCandidates));
        var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        if (choice is "legal" or "blinked")
            Assert.Same(target, Assert.Single(Assert.Single(ability.ChosenTargets)));
        else
            Assert.Empty(Assert.Single(ability.ChosenTargets));

        if (choice == "blinked")
        {
            var oldReference = target.Ref;
            game.Leave(target, ZoneType.Exile);
            await game.EnterAsync(game.Carol, target);
            Assert.NotEqual(oldReference, target.Ref);
        }
        await game.ResolveAsync();

        Assert.Equal(destination, target.Zone);
        Assert.Equal(destination == ZoneType.Hand, game.Carol.Zones.Hand.GetCards().Contains(target));
        Assert.DoesNotContain(target, game.Bob.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Battlefield, higher.Zone);
    }

    [Fact]
    [ThreeSeatProof("Hammerhead Tyrant", 2, OpponentWordings.AnOpponent)]
    public async Task HammerheadTyrantAtThreeSeatsOffersEitherOpponentAndReturnsToTheOwner()
    {
        using var game = new TestGame(carol: new());
        var payer = game.Alice;
        game.SetTurn(payer);
        game.Place(payer, "Hammerhead Tyrant");
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Hill Giant");
        game.Place(payer, "Grizzly Bears");
        var offer = new TargetOffer(carols);

        await CastDoubleX(game, payer, 2);
        await Announce(game, payer, offer);
        await game.ResolveAsync();

        Assert.Equal(new object[] { bobs, carols }, Assert.Single(offer.Requests).LegalCandidates);
        Assert.Contains(carols, game.Carol.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Battlefield, bobs.Zone);
    }

    [Fact]
    public async Task TheAnnouncedValueCapsWhatTheControllerIsOffered()
    {
        using var game = new TestGame(carol: new());
        var payer = game.Alice;
        game.SetTurn(payer);
        var bearer = PlaceBearer(game, payer);
        var equal = game.Place(game.Bob, "Hill Giant");
        var lower = game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Bob, "Air Elemental");
        game.Place(game.Bob, "Slippery Bogle");
        game.Place(payer, "Hill Giant");
        game.Place(game.Carol, "Island");
        var offer = new TargetOffer(equal);

        await CastDoubleX(game, payer, 2);
        bearer.ChangeController(game.Bob);
        await Announce(game, payer, offer);

        var request = Assert.Single(offer.Requests);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(1, request.MaxTargets);
        Assert.Equal(3, request.LegalCandidates.Count);
        Assert.Contains(bearer, request.LegalCandidates);
        Assert.Contains(equal, request.LegalCandidates);
        Assert.Contains(lower, request.LegalCandidates);
        var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(equal, Assert.Single(Assert.Single(ability.ChosenTargets)));
    }

    [Theory]
    [InlineData("opponent", true)]
    [InlineData("controller", false)]
    [InlineData("higher value", false)]
    [InlineData("land", false)]
    [InlineData("blink", false)]
    public async Task RetargetAndResolutionKeepTheSameCastLimit(string change, bool resolves)
    {
        using var game = new TestGame(carol: new());
        var payer = game.Alice;
        game.SetTurn(payer);
        PlaceBearer(game, payer);
        var lower = game.Place(game.Bob, "Grizzly Bears");
        var equal = (Permanent)game.Place(game.Bob, "Hill Giant");
        var higher = (Permanent)game.Place(game.Carol, "Air Elemental");
        var land = (Permanent)game.Place(game.Carol, "Island");
        await CastDoubleX(game, payer, 2);
        await Announce(game, payer, new TargetOffer(lower));

        var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.False(new TargetChange(ability, game.Context(payer)).TryApply([higher]));
        Assert.True(new TargetChange(ability, game.Context(payer)).TryApply([equal]));
        switch (change)
        {
            case "opponent":
                equal.ChangeController(game.Carol);
                break;
            case "controller":
                equal.ChangeController(payer);
                break;
            case "higher value":
                CopyEffects.RegisterCopy(game.Services.Effects, equal, higher);
                Assert.Equal(5, equal.GetEffectiveManaValue());
                break;
            case "land":
                CopyEffects.RegisterCopy(game.Services.Effects, equal, land);
                Assert.Equal(0, equal.GetEffectiveManaValue());
                break;
            case "blink":
                game.Leave(equal, ZoneType.Exile);
                await game.EnterAsync(game.Bob, equal);
                break;
        }

        Assert.Equal(!resolves, ability.EveryChosenTargetIsIllegal(game.Context(payer)));
        await game.ResolveAsync();
        Assert.Equal(resolves ? 1 : 0, equal.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task OverlappingFiringsKeepSeparateCapsAndAnEmptyChoiceKeepsItsSlot()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer);
        PlaceBearer(game, payer);
        var zero = game.Place(game.Bob, "Ornithopter");
        var two = game.Place(game.Bob, "Grizzly Bears");
        Assert.Empty(TargetEvaluator.Candidates(Targets, game.Context(payer), new TargetChooser(payer)));
        var offer = new TargetOffer(two);
        await CastDoubleX(game, payer, 1);
        await Announce(game, payer, offer);
        await CastDoubleX(game, payer, 0);
        await Announce(game, payer, offer);

        Assert.Equal(2, offer.Requests.Count);
        var byCount = offer.Requests.OrderBy(request => request.LegalCandidates.Count).ToArray();
        Assert.Same(zero, Assert.Single(byCount[0].LegalCandidates));
        Assert.Equal(2, byCount[1].LegalCandidates.Count);
        Assert.Contains(two, byCount[1].LegalCandidates);
        var byLimit = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .OrderBy(ability => ability.TriggeringSpellManaValue).ToArray();
        Assert.Equal(new int?[] { 0, 2 }, byLimit.Select(firing => firing.TriggeringSpellManaValue));
        Assert.Empty(Assert.Single(byLimit[0].ChosenTargets));
        Assert.False(byLimit[0].EveryChosenTargetIsIllegal(game.Context(payer)));
        Assert.Same(two, Assert.Single(Assert.Single(byLimit[1].ChosenTargets)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task AModeWithRequiredTargetsUsesTheCapToDetermineAvailability(int x, int expectedMode)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        game.SetTurn(payer);
        var equal = game.Place(game.Bob, "Hill Giant");
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Put a counter on the target.", Seq.Of(Targets with { Min = 1 }),
                new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1)),
            new ModeDef("Gain one life.", default, new EffectDef.GainLife(QuantityDef.Of(1)))));
        var frame = new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null), modes);
        game.Place(payer, DefinitionBuild.Build(
            CardDefinition.Creature("Modal cast target fixture", "{G}", 1, 1).WithAbility(frame), payer));
        await CastDoubleX(game, payer, x);
        var offer = new TargetOffer(equal);
        await Announce(game, payer, offer);

        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var mode = firing.ModeOfEntry(firing.Id);
        Assert.NotNull(mode);
        Assert.Equal(expectedMode, Assert.Single(mode.Value.Choice));
        Assert.Equal(expectedMode == 0 ? 1 : 0, offer.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringKeepsItsCapInNestedForks(bool stacked)
    {
        using var live = new TestGame(carol: new());
        var payer = live.Alice;
        live.SetTurn(payer);
        var source = PlaceBearer(live, payer);
        var equal = (Permanent)live.Place(live.Bob, "Hill Giant");
        var higher = live.Place(live.Carol, "Air Elemental");
        await CastDoubleX(live, payer, 2);
        using (live.Game.EnterScope())
        {
            Fx.Counter(live.Services.Stack, Assert.IsType<Majik.Core.Spells.Spell>(live.Services.Stack.Top));
            live.Leave(source, ZoneType.Graveyard);
        }
        if (stacked) await Announce(live, payer, new TargetOffer(equal));

        var fork = Fork(live.Game);
        var child = Fork(fork.Copy.Game);
        foreach (var (copy, agent) in new[] { fork, child })
        {
            Assert.True(copy.State.IsComplete);
            var target = Assert.IsAssignableFrom<Permanent>(copy.Game.TryGet(equal.Ref));
            if (!stacked) agent.QueueTargets([target]);
            using (copy.Driver.Open())
            {
                var controller = copy.Game.Players.Single(player => player.Id == payer.Id);
                if (!stacked)
                    await copy.Game.Services.Triggers.PutPendingTriggersOnStackAsync(controller,
                        copy.Game.Players.ToDictionary(player => player, _ => (IPlayerAgent)agent),
                        copy.Driver.ContextFor(controller));
                var firing = Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top);
                Assert.Equal(4, firing.TriggeringSpellManaValue);
                Assert.Same(target, Assert.Single(Assert.Single(firing.ChosenTargets)));
                var above = Assert.IsAssignableFrom<Permanent>(copy.Game.TryGet(higher.Ref));
                Assert.False(new TargetChange(firing, copy.Driver.ContextFor(controller)).TryApply([above]));
                await copy.Driver.PriorityRoundAsync();
            }
            Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        }
        Assert.Equal(0, equal.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static (SandboxGame Copy, ScriptedAgent Agent) Fork(Majik.Core.Game.Game game)
    {
        var agent = new ScriptedAgent { PlainAnswers = true };
        return (SandboxGame.From(game.Players, new GameRandom(1), _ => agent, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared), agent);
    }

    private static Permanent PlaceBearer(TestGame game, Player controller, EffectDef? effect = null)
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
            effect ?? new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1), Seq.Of(Targets));
        return (Permanent)game.Place(controller, DefinitionBuild.Build(
            CardDefinition.Creature("Cast target fixture", "{G}", 1, 1).WithAbility(frame), controller));
    }

    private static async Task CastDoubleX(TestGame game, Player caster, int x)
    {
        var spell = game.Place(caster, DefinitionBuild.Build(CardDefinition.Instant("Variable mana fixture", "{X}{X}")
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build(), caster), ZoneType.Hand);
        if (x > 0) game.AddMana(caster, (2 * x).ToString(System.Globalization.CultureInfo.InvariantCulture));
        game.Script(caster).QueueX(x);
        Assert.True(await game.CastAsync(caster, spell));
    }

    private static async Task Announce(TestGame game, Player controller, IPlayerAgent agent)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(controller,
            game.Players.ToDictionary(player => player, player => player == controller ? agent : game.Script(player)),
            game.Context(controller));
    }

    private sealed class TargetOffer(object? choice) : DelegatingAgent
    {
        public List<TargetRequest> Requests { get; } = [];

        public override Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request,
            CancellationToken ct = default)
        {
            Requests.Add(request);
            IReadOnlyList<object> answer = choice is not null && request.LegalCandidates.Contains(choice) ? [choice] : [];
            return Task.FromResult(answer);
        }
    }
}
