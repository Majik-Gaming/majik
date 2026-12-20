using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class RipjawRaptorInAGameTests
{
    internal const string Raptor = "Ripjaw Raptor";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.DamageReceivedDraw;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCompleteCardEntersFromItsDeckAndDrawsOnceFromTwoBlockers(int seats)
    {
        CardPlayability.RefusedIn([Raptor], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Raptor, .. ScenarioKit.Library]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            playersGame: true);
        var caster = game.Players[^1];
        var card = (Permanent)caster.Zones.Library.GetCards().Single(c => c.Name == Raptor);
        game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "2GG");
        (await game.CastAsync(caster, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        await Verify(game, caster, game.Alice, card);
    }

    internal static async Task Verify(TestGame game, Player controller, Player defender, Permanent raptor,
        bool lethal = false, bool prevented = false)
    {
        var secondName = lethal ? "Hill Giant" : "Runeclaw Bear";
        var first = game.Place(defender, "Grizzly Bears");
        var second = game.Place(defender, secondName);
        raptor.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(raptor, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new((Permanent)first, raptor), new((Permanent)second, raptor)]));
        var damage = game.Record<CombatDamageDealtEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(controller);

        var hits = damage.Where(hit => hit.TargetCard == raptor).Select(hit => (hit.SourceCard, hit.Amount));
        if (prevented)
            hits.Should().BeEmpty();
        else
            hits.Should().BeEquivalentTo(new[] { ((ICard?)first, 2), ((ICard?)second, lethal ? 3 : 2) });
        draws.Select(draw => draw.Player).Should().Equal(Enumerable.Repeat(controller, prevented ? 1 : 2));
        raptor.Zone.Should().Be(lethal ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Damage Fixture", "", 4, 5);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return Verify(game, game.Alice, game.Bob, source);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task LethalSimultaneousDamageStillDrawsForTheThirdSeat()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Carol, Raptor);
        await Verify(game, game.Carol, game.Bob, source, lethal: true);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task FullyPreventingDamageProducesNoFiring()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Raptor);
        game.Services.Replacements.Register(new PreventAllDamageToCreatureShield(source));
        await Verify(game, game.Alice, game.Bob, source, prevented: true);
    }

    [Fact]
    public async Task TwoSeparateSpellsProduceTwoDraws()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = game.Place(game.Carol, Raptor);
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", source);
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", source);

        await game.ResolveAsync();

        draws.Select(draw => draw.Player).Should().Equal(game.Carol, game.Carol);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringKeepsTheControllerAtTheDamageEvent()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Raptor);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Runeclaw Bear");
        var draws = game.Record<CardDrawnEvent>();

        await DealTogether(game, new(source, 2, first), new(source, 2, second));
        var firing = FiringFor(game, source);
        firing.ControllerWhenTriggered.Should().BeSameAs(game.Carol);
        firing.TriggeringAmount.Should().Be(4);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        await game.ResolveAsync();

        source.Controller.Should().BeSameAs(game.Bob);
        draws.Select(draw => draw.Player).Should().Equal(game.Carol);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyAndTheOriginalEachSeeTheirOwnCombinedDamage()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Alice, Raptor);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var attacker = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Runeclaw Bear");
        var draws = game.Record<CardDrawnEvent>();

        await DealTogether(game, new(original, 1, attacker), new(copy, 2, attacker), new(copy, 2, second));
        FiringFor(game, original).TriggeringAmount.Should().Be(1);
        FiringFor(game, copy).TriggeringAmount.Should().Be(4);
        await game.ResolveAsync();

        draws.Select(draw => draw.Player).Should().BeEquivalentTo([game.Alice, game.Carol]);
    }

    [Fact]
    public async Task ASimultaneousInstructionPreservesSourceSpecificFirings()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = game.Place(game.Alice, Raptor);
        var obliterator = game.Place(game.Alice, "Phyrexian Obliterator");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Runeclaw Bear");

        await DealTogether(game, new(source, 2, first), new(obliterator, 2, first), new(source, 1, second),
            new(obliterator, 3, second));

        FiringFor(game, source).TriggeringAmount.Should().Be(3);
        game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().Where(firing => firing.Source == obliterator)
            .Select(firing => (firing.TriggeringPlayer, firing.TriggeringAmount))
            .Should().BeEquivalentTo(new[] { ((Player?)game.Bob, (int?)2), ((Player?)game.Carol, (int?)3) });
    }

    [Fact]
    public async Task AReturnedCardDoesNotInheritAnEarlierRecipientsOccurrence()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = game.Place(game.Alice, Raptor);
        var dealer = game.Place(game.Bob, "Grizzly Bears");
        var old = source.Ref;
        var draws = game.Record<CardDrawnEvent>();

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(source, 1, dealer);
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            DamageFunnel.Deal(source, 2, dealer);
        }

        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>();
        firings.Select(firing => (firing.SourceObject, firing.TriggeringAmount))
            .Should().BeEquivalentTo(new[] { (old, (int?)1), (source.Ref, (int?)2) });
        await game.ResolveAsync();
        draws.Select(draw => draw.Player).Should().Equal(game.Alice, game.Alice);
    }

    [Fact]
    public async Task ACombatSnapshotRestoresOneCombinedFiringAtPriority()
    {
        const int seed = 34885;
        using var live = Position(seed);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var offer = await Next(prompts.Reader);
        while (live.CurrentPhase != StepStateType.CombatDamage || live.LiveStack.Top is not TriggeredAbility)
        {
            var command = CombatAnswer(live, offer);
            await live.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts.Reader);
        }

        var trigger = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        trigger.TriggeringAmount.Should().Be(4);
        live.LiveStack.Count.Should().Be(1);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seed),
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredOffer = newer;

        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        (restored.Id, restored.SourceObject, restored.Controller.Id, restored.TriggeringAmount, replay.LiveStack.TopEntryId)
            .Should().Be((trigger.Id, trigger.SourceObject, trigger.Controller.Id, trigger.TriggeringAmount, live.LiveStack.TopEntryId));
        restoredOffer.ExpectedKinds.Should().Equal(offer.ExpectedKinds);
        await FinishCombat(live, prompts.Reader, offer);
        await FinishCombat(replay, replayPrompts.Reader, restoredOffer);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
    }

    private static GameFacade Position(int seed)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        return LiveTable.Create(new Seat(Battlefield: [Raptor]), new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]),
            new Seat(), new Seat()).Facade;
    }

    private static GameCommand CombatAnswer(GameFacade game, PromptDto offer)
    {
        var attacker = game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Raptor).InstanceId;
        if (offer.AttackOptions is not null)
            return new DeclareAttackersCommand([new(attacker, game.Bob.Id)]);
        if (offer.BlockOptions is not null)
            return new DeclareBlockersCommand(offer.PlayerId == game.Bob.Id
                ? game.Bob.Zones.Battlefield.CardsView.Select(card => new BlockerDeclarationDto(card.InstanceId, attacker)).ToArray()
                : []);
        if (offer.DamageDivisionView is { } division)
            return new ChooseDamageDivisionCommand(division.Targets.Select(target => new DamageDivisionAllocationDto(target.TargetId, 2)).ToArray());
        return SnapshotReplayTests.NextCommand(game, offer);
    }

    private static async Task FinishCombat(GameFacade game, ChannelReader<PromptDto> reader, PromptDto offer)
    {
        var before = game.Alice.Zones.Hand.Count;
        while (game.CurrentPhase == StepStateType.CombatDamage)
        {
            await game.SubmitAsync(new PassPriorityCommand { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(reader);
        }
        game.Alice.Zones.Hand.Count.Should().Be(before + 1);
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static TriggeredAbility FiringFor(TestGame game, ICard source) =>
        game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().Single(firing => firing.Source == source);

    private static async Task DealTogether(TestGame game, params DamageToDeal[] hits)
    {
        var controller = game.Bob;
        var context = ResolutionContext.For(controller, game.Script(controller), game.Context(controller), chosenTargets: null);
        await DamageFunnel.DealTogetherAsync(hits, context);
    }
}
