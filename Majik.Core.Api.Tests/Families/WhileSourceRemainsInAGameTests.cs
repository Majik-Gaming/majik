using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 611.2b, 400.7 — one resolved instruction takes control, removes all abilities and stops combat for as long
/// as its source remains on the battlefield (Project item 350776190).</summary>
public sealed partial class WhileSourceRemainsInAGameTests
{
    private static DurationDef.Conditional Remains => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)));

    private static EffectDef Taking => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.GainControl(0) { Duration = Remains },
        new EffectDef.LoseAllAbilities(new Affected.Target(0), Remains),
        new EffectDef.RestrictCombat(new Affected.Target(0),
            Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock), Remains)));

    private static Permanent Source(TestGame game, Player player, string name = "Take source")
    {
        var source = game.Place(player, new Artifact(name, "{1}"));
        new ActivatedAbilityDef(Seq<CostDef>.Empty, Seq.Of(TargetSpec.Target("target permanent")), Taking, TimingDef.AnyTime)
            .Materialize(new FrameBuildContext(source, new CardBuildContext(player, null, game.Services), 0));
        return source;
    }

    private static Task<bool> Activate(TestGame game, Player player, Permanent source, Permanent target) =>
        game.ActivateAsync(player, source.Abilities.OfType<IActivatedAbility>().Single(), target);

    private static async Task Take(TestGame game, Player player, Permanent source, Permanent target)
    {
        (await Activate(game, player, source, target)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static (bool Attack, bool Block) Restricted(TestGame game, Permanent permanent) =>
        (game.Services.Effects.HasRestriction(permanent, CombatRestriction.CannotAttack),
            game.Services.Effects.HasRestriction(permanent, CombatRestriction.CannotBlock));

    private static void Taken(TestGame game, Permanent target, Player by)
    {
        target.Controller.Should().BeSameAs(by);
        target.Abilities.Should().BeEmpty();
        Restricted(game, target).Should().Be((true, true));
    }

    private static void Free(TestGame game, Permanent target, Player owner)
    {
        target.Controller.Should().BeSameAs(owner);
        target.Abilities.Should().NotBeEmpty();
        Restricted(game, target).Should().Be((false, false));
    }

    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    public async Task WhenTheSourceLeaves_AllThreePartsEndTogether(ZoneType to)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);
        Taken(game, warden, game.Alice);
        var seen = new List<(bool Back, bool Abilities, bool Free)>();
        game.Services.EventBus.Subscribe<ContinuousEffectRemovedEvent>(_ => seen.Add((
            warden.Controller == game.Bob, warden.Abilities.Count > 0, Restricted(game, warden) == (false, false))));

        game.Leave(source, to);

        Free(game, warden, game.Bob);
        seen.Should().NotBeEmpty().And.OnlyContain(s => s.Back && s.Abilities && s.Free, "no event shows a partial state");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatLeftBeforeResolution_DoesNothingAtAll(bool returned)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        (await Activate(game, game.Alice, source, warden)).Should().BeTrue();

        game.Leave(source, ZoneType.Exile);
        if (returned) game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Free(game, warden, game.Bob);
    }

    [Fact]
    public async Task ASourceThatUntapsAndTapsAgainInResponse_StartsNeitherPart()
    {
        using var game = new TestGame();
        var tapped = new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.Tapped)));
        var source = game.Place(game.Alice, new Artifact("Tapped source", "{1}"));
        var both = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.LoseAllAbilities(new Affected.Target(0), tapped),
            new EffectDef.RestrictCombat(new Affected.Target(0), Seq.Of(CombatRestriction.CannotBlock), tapped)));
        new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), Seq.Of(TargetSpec.Target("target creature")),
            both, TimingDef.AnyTime).Materialize(new FrameBuildContext(source,
                new CardBuildContext(game.Alice, null, game.Services), 0));
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        (await Activate(game, game.Alice, source, warden)).Should().BeTrue();

        Fx.Untap(source);
        Fx.Tap(source, game.Alice);
        await game.ResolveAsync();

        warden.Abilities.Should().NotBeEmpty("CR 611.2b: the duration ended after the ability was activated");
        Restricted(game, warden).Should().Be((false, false));
    }

    [Fact]
    public async Task ASourceThatChangesControlOrLosesItsAbilities_KeepsTheEffect()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        source.ChangeController(game.Bob);
        using (game.Game.EnterScope()) game.Services.Effects.Register(AbilityEffects.LoseAll(source));

        Taken(game, warden, game.Alice);
    }

    [Fact]
    public async Task ATargetThatBlinks_IsANewObjectWithItsAbilitiesAndNoRestriction()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        game.Leave(warden, ZoneType.Exile);
        await game.EnterAsync(game.Bob, (Card)warden);

        Free(game, warden, game.Bob);
    }

    [Fact]
    public async Task AStolenArtifactThatBecomesACreature_CanNeitherAttackNorBlock()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var relic = (Permanent)game.Place(game.Bob, new Artifact("Relic", "{2}"));
        await Take(game, game.Alice, source, relic);
        TypeEffects.RegisterLandAnimation(game.Services.Effects, relic, null, 2, 2, grantsHaste: true);
        relic.IsEffectivelyCreature().Should().BeTrue();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 3);

        CombatDeclarationRules.AttackerReason(relic, game.Alice, game.Services.Effects).Should().NotBeNull();
        CombatDeclarationRules.ForbiddenToAttack(relic, game.Services.Effects).Should().BeTrue();
        CombatDeclarationRules.EligibleBlockers(game.Alice, game.Services.Effects).Should().NotContain(relic);

        game.Leave(source, ZoneType.Graveyard);
        relic.Controller.Should().BeSameAs(game.Bob);
        Restricted(game, relic).Should().Be((false, false));
        CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects).Should().Contain(relic);
    }

    [Theory]
    [InlineData("Darksteel Citadel")]
    [InlineData("Smuggler's Copter")]
    public async Task AStolenLandOrVehicle_HasNoAbilityAndReturnsToItsController(string name)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var stolen = (Permanent)game.Place(game.Bob, name);
        await Take(game, game.Alice, source, stolen);

        Taken(game, stolen, game.Alice);

        game.Leave(source, ZoneType.Graveyard);
        Free(game, stolen, game.Bob);
    }

    [Fact]
    public async Task AnEarlierGrantedAbilityGoes_AndALaterOneStays()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(warden, "Flying"));
        await Take(game, game.Alice, source, warden);
        warden.HasEffectiveKeyword("Flying").Should().BeFalse();

        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(warden, "Vigilance"));

        warden.HasEffectiveKeyword("Vigilance").Should().BeTrue("CR 613.7: a later grant is not removed");
        warden.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public async Task OfTwoEffects_WhenTheLaterSourceLeaves_TheEarlierOneStays()
    {
        using var game = new TestGame(carol: new TestSeat());
        var first = Source(game, game.Alice, "First source");
        var second = Source(game, game.Carol, "Second source");
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, first, warden);
        await Take(game, game.Carol, second, warden);
        Taken(game, warden, game.Carol);

        game.Leave(second, ZoneType.Graveyard);
        Taken(game, warden, game.Alice);

        game.Leave(first, ZoneType.Graveyard);
        Free(game, warden, game.Bob);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartingPlayer_EndsWhatTheirSourceDid(bool fourSeats)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: fourSeats ? new TestSeat() : null);
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        game.CheckStateBasedActions();

        Free(game, warden, game.Bob);
    }

    [Fact]
    public async Task ADepartingOwner_TakesTheStolenPermanentWithThem()
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        game.CheckStateBasedActions();

        warden.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.Zones.Battlefield.CardsView.Should().NotContain(warden);
    }

    [Fact]
    public async Task ACreatureThatDiesWithTheSource_HadNoDiesAbility()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var traveler = (Permanent)game.Place(game.Bob, "Doomed Traveler");
        await Take(game, game.Alice, source, traveler);
        var before = game.Players.Sum(p => p.Zones.Battlefield.CardsView.Count);

        game.Services.Zones.MoveCardsTo([
            new(source, ZoneType.Graveyard, game.Alice),
            new(traveler, ZoneType.Graveyard, game.Bob),
        ]);
        await game.ResolveAsync();

        game.Players.Sum(p => p.Zones.Battlefield.CardsView.Count).Should().Be(before - 2, "CR 603.10a: no Spirit token");
    }

    [Fact]
    public async Task AForkAfterResolution_EndsOnlyItsOwnParts()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        var copy = GameStateCloner.Clone(game.Players);
        var nested = GameStateCloner.Clone(copy.Players);
        foreach (var fork in new[] { nested, copy })
        {
            var forkWarden = (Permanent)fork.CardMap[warden.InstanceId];
            var forkSource = (Permanent)fork.CardMap[source.InstanceId];
            var forkAlice = forkSource.Controller!;
            var effects = fork.Effects!;
            (forkWarden.Abilities.Count, effects.HasRestriction(forkWarden, CombatRestriction.CannotAttack),
                effects.HasRestriction(forkWarden, CombatRestriction.CannotBlock)).Should().Be((0, true, true));
            forkWarden.Controller.Should().BeSameAs(forkAlice);

            forkAlice.Zones.Battlefield.RemoveCard(forkSource);
            forkAlice.Zones.Graveyard.AddCard(forkSource);

            (forkWarden.Abilities.Count > 0, effects.HasRestriction(forkWarden, CombatRestriction.CannotAttack),
                effects.HasRestriction(forkWarden, CombatRestriction.CannotBlock)).Should().Be((true, false, false));
            forkWarden.Controller.Should().NotBeSameAs(forkAlice);
            Taken(game, warden, game.Alice);
        }

        game.Leave(source, ZoneType.Graveyard);
        Free(game, warden, game.Bob);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveAtTheTargetChoiceOrAfterResolution_RestoresTheSameState(bool resolved)
    {
        static GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(), new Seat()).Facade;
            var player = facade.Seats[0];
            var source = new Artifact("Take source", "{1}");
            facade.Place(player, source, ZoneType.Battlefield);
            facade.Place(facade.Seats[1], new Creature("Borrowed creature", "{2}", 2, 2), ZoneType.Battlefield);
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()),
                    Seq.Of(TargetSpec.Target("target creature")), Taking, TimingDef.AnyTime)
                .Materialize(new FrameBuildContext(source, new CardBuildContext(player, null, player.Game!.Services), 0));
            return facade;
        }

        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(19)).WaitAsync(HangGuard.Bound);
        static Permanent Named(GameFacade table, string name) => table.Seats.SelectMany(seat =>
            seat.Zones.Battlefield.GetCards()).OfType<Permanent>().Single(c => c.Name == name);
        var source = Named(game, "Take source");
        var target = Named(game, "Borrowed creature");
        var activated = false;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var choosing = prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand));
            if (resolved ? target.Controller == game.Seats[0] : choosing) break;
            GameCommand command;
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand))) command = new MulliganCommand(true);
            else if (choosing) command = new ChooseTargetsCommand([target.InstanceId]);
            else if (!activated && prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == source.InstanceId) is { } offer)
            {
                activated = true;
                command = new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
            }
            else command = new PassPriorityCommand();
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, Position).WaitAsync(HangGuard.Bound);

        var borrowed = Named(restored, "Borrowed creature");
        borrowed.Controller.Should().BeSameAs(restored.Seats[resolved ? 0 : 1]);
        var effects = restored.Seats[0].Game!.Services.Effects;
        effects.HasRestriction(borrowed, CombatRestriction.CannotAttack).Should().Be(resolved);
        effects.HasRestriction(borrowed, CombatRestriction.CannotBlock).Should().Be(resolved);
    }
}
