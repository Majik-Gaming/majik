using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays Hulking Raptor in real games and checks its installed Ward.")]
public sealed class HulkingRaptorInAGameTests
{
    private const string Raptor = "Hulking Raptor";

    [Theory]
    [InlineData(null)]
    [InlineData("Ward")]
    [InlineData("ward")]
    [InlineData("WARD")]
    public async Task AnExtraLegacyWardCountersShockEvenAfterTheCasterAgreesToPay(string? keywordName)
    {
        var extraWard = keywordName is not null;
        using var game = Table(2, playersGame: true);
        var raptor = (Creature)game.Alice.Zones.Library.GetCards().Single(card => card.Name == Raptor);
        game.Place(game.Alice, raptor);
        if (extraWard)
        {
            var extra = WardTriggerWiring.Attach(new WardEffect(raptor, ManaCost.Parse("{1}")), game.Alice,
                stackFallback: game.Services.Stack, triggers: game.Services.Triggers);
            extra.Program.Should().BeNull();
            extra.KeywordName = keywordName;
        }
        var row = EmbeddedCardRepository.Shared.GetByName(Raptor)!;
        var check = ConstructedTriggers.Check(row, raptor, CardRecords.All[Raptor], new List<IAbility>());

        var caster = game.Bob;
        var shock = game.Place(caster, "Shock", ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "{R}{G}{G}");
        game.Script(caster).QueueYesNo(true);
        if (extraWard) game.Script(caster).QueueYesNo(true);
        var countered = game.Record<SpellCounteredEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();

        (await game.CastAsync(caster, shock, raptor)).Should().BeTrue();
        await game.ResolveAsync();

        stacked.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().HaveCount(extraWard ? 2 : 1);
        raptor.Damage.Should().Be(extraWard ? 0 : 2);
        if (extraWard) countered.Should().ContainSingle().Which.CounteredSpell.Card.Should().BeSameAs(shock);
        else countered.Should().BeEmpty();

        if (extraWard) check.Problems.Should().ContainSingle().Which.Should().Contain("unmatched Ward installation");
        else check.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(2, 2, false)]
    [InlineData(4, 2, true)]
    [InlineData(4, 2, false)]
    [InlineData(4, 1, false)]
    [Validates(Raptor, 1)]
    public async Task WardChargesTheOpposingCasterOrCountersTheirSpell(int seats, int reserve, bool pay)
    {
        using var game = Table(seats);
        var raptor = (Creature)game.Place(game.Alice, Raptor);
        var controller = game.Players.Last();
        game.Services.Effects.Register(ControlEffects.Gain(raptor, controller));
        raptor.Controller.Should().BeSameAs(controller);
        var caster = game.Alice;
        var shock = game.Place(caster, "Shock", ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, reserve == 2 ? "{R}{G}{G}" : "{R}{G}");
        game.AddMana(controller, "{C}{C}");
        if (reserve == 2) game.Script(caster).QueueYesNo(pay);
        var countered = game.Record<SpellCounteredEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();

        (await game.CastAsync(caster, shock, raptor)).Should().BeTrue();
        await game.ResolveAsync();

        var ward = stacked.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().ContainSingle().Subject;
        ward.Source.Should().BeSameAs(raptor);
        ward.Controller.Should().BeSameAs(controller);
        controller.ManaPool.Total.Should().Be(2);
        caster.ManaPool.Total.Should().Be(pay ? 0 : reserve);
        shock.Zone.Should().Be(ZoneType.Graveyard);
        raptor.Damage.Should().Be(pay ? 2 : 0);
        if (pay) countered.Should().BeEmpty();
        else
        {
            var counter = countered.Should().ContainSingle().Subject;
            counter.CounteredSpell.Card.Should().BeSameAs(shock);
            counter.CounteringController.Should().BeSameAs(controller);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Raptor, 1)]
    public async Task WardLetsTheCurrentControllerTargetTheirRaptor(int seats)
    {
        using var game = Table(seats);
        var raptor = (Creature)game.Place(game.Alice, Raptor);
        var controller = game.Players.Last();
        game.Services.Effects.Register(ControlEffects.Gain(raptor, controller));
        var shock = game.Place(controller, "Shock", ZoneType.Hand);
        game.SetTurn(controller);
        game.AddMana(controller, "{R}");
        var stacked = game.Record<StackObjectAddedEvent>();

        (await game.CastAsync(controller, shock, raptor)).Should().BeTrue();
        await game.ResolveAsync();

        stacked.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().BeEmpty();
        raptor.Damage.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WardChargesForAnOpponentsLoyaltyAbilityAtFourSeats(bool pay)
    {
        using var game = Table(4);
        var raptor = game.Place(game.Alice, Raptor);
        var activator = game.Players.Last();
        var teferi = await game.EnterAsync(activator, "Teferi, Time Raveler");
        var island = game.Place(activator, "Island", ZoneType.Library);
        game.SetTurn(activator);
        game.AddMana(activator, "{C}{C}");
        game.Script(activator).QueueTargets([raptor]);
        game.Script(activator).QueueYesNo(pay);
        var stacked = game.Record<StackObjectAddedEvent>();
        var bounce = teferi.Abilities.OfType<LoyaltyAbility>().Single(ability => ability.LoyaltyChange == -3);

        (await game.ActAsync(activator, new PriorityAction.ActivateLoyaltyAbility(bounce, []))).Should().BeTrue();
        await game.ResolveAsync();

        stacked.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().ContainSingle().Which.Source.Should().BeSameAs(raptor);
        raptor.Zone.Should().Be(pay ? ZoneType.Hand : ZoneType.Battlefield);
        island.Zone.Should().Be(pay ? ZoneType.Hand : ZoneType.Library);
        activator.ManaPool.Total.Should().Be(pay ? 0 : 2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Raptor, 2)]
    public async Task OnlyTheCurrentControllersFirstMainPhaseAddsTwoGreen(int seats)
    {
        using var game = Table(seats);
        var raptor = (Creature)game.Place(game.Alice, Raptor);
        var controller = game.Players.Last();
        game.Services.Effects.Register(ControlEffects.Gain(raptor, controller));
        var stacked = game.Record<StackObjectAddedEvent>();

        game.SetTurn(game.Alice, StepStateType.Draw);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        stacked.Should().BeEmpty();
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);

        game.SetTurn(controller, StepStateType.Untap, turn: seats);
        await game.BeginStepAsync(StepStateType.Upkeep);
        stacked.Should().BeEmpty();
        game.SetTurn(controller, StepStateType.Draw, turn: seats);
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);
        await game.BeginStepAsync(StepStateType.PreCombatMain);
        var trigger = stacked.Should().ContainSingle().Subject.StackObject.Should().BeAssignableTo<ITriggeredAbility>().Subject;
        trigger.Source.Should().BeSameAs(raptor);
        trigger.Controller.Should().BeSameAs(controller);
        HasTwoGreenFrom(controller, raptor);
        game.Players.Where(player => player != controller).Should().OnlyContain(player => player.ManaPool.Total == 0);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.BeginStepAsync(StepStateType.PostCombatMain);
        stacked.Should().ContainSingle();
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);
    }

    [Fact]
    public async Task ASearchForkCanPayWardAndProduceManaLocally()
    {
        using var game = Table(4);
        var raptor = (Creature)game.Place(game.Alice, Raptor);
        var caster = game.Players.Last();
        var shock = game.Place(caster, "Shock", ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "{R}{C}{C}");
        (await game.CastAsync(caster, shock, raptor)).Should().BeTrue();

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new HeuristicBotAgent(),
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forkRaptor = (Creature)fork.State.CopyOf(raptor);
        var forkCaster = fork.State.PlayerFor(caster);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            forkRaptor.Damage.Should().Be(2);
            forkCaster.ManaPool.Total.Should().Be(0);

            fork.Game.Services.Effects.Register(ControlEffects.Gain(forkRaptor, forkCaster));
            fork.Driver.SetPosition(forkCaster, 5, StepStateType.Draw);
            fork.Driver.BeginStep(StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
            HasTwoGreenFrom(forkCaster, forkRaptor);
        }

        raptor.Damage.Should().Be(0);
        raptor.Controller.Should().BeSameAs(game.Alice);
        caster.ManaPool.Total.Should().Be(2);
        shock.Zone.Should().Be(ZoneType.Stack);
        game.Script(caster).QueueYesNo(false);
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();
        countered.Should().ContainSingle().Which.CounteredSpell.Card.Should().BeSameAs(shock);
        raptor.Damage.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionCommanderGameLetsThePlayerCastTheRaptor(int seats)
    {
        using var game = Table(seats, playersGame: true);
        var raptor = game.Alice.Zones.Library.GetCards().Should().ContainSingle(card => card.Name == Raptor).Subject;
        game.Place(game.Alice, raptor, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{C}{C}{G}{G}");

        (await game.CastAsync(game.Alice, raptor)).Should().BeTrue();
        await game.ResolveAsync();

        raptor.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    private static TestGame Table(int seats, bool playersGame = false)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        return new TestGame(alice: playersGame ? seat with { Deck = [Raptor] } : seat, bob: seat,
            carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: playersGame);
    }

    private static void HasTwoGreenFrom(Player player, Permanent source)
    {
        player.ManaPool.Units.Should().HaveCount(2).And.OnlyContain(unit =>
            unit.Color == ManaColor.Green && unit.Source == source.Ref && unit.Lasts == ManaDuration.Step);
    }
}
