using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class QualifiedAttackStunGame
{
    internal static Task PlayReading(TestGame game, string printed, TriggeredAbilityDef? ability)
    {
        // Read the expected subtype from the original printed words, independently of the played frame.
        const string prefix = "Whenever ~ attacks while you don't control another ";
        const string suffix = ", put a stun counter on it.";
        printed.Should().StartWith(prefix).And.EndWith(suffix);
        var subtype = Enum.Parse<CardSubtype>(printed[prefix.Length..^suffix.Length]);
        var builder = CardDefinition.Creature("Attacker fixture", "{2}{G}", 6, 6).WithSubtype(subtype);
        if (ability is not null) builder.WithAbility(ability);
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(builder.Build(), game.Alice));
        var bystander = Witness(game, game.Alice, subtype == CardSubtype.Bird ? CardSubtype.Dinosaur : CardSubtype.Bird);
        Witness(game, game.Bob, subtype);
        return VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: 1, companions: [bystander]);
    }

    internal static Permanent Witness(TestGame game, Player controller, CardSubtype subtype)
    {
        var witness = CardDefinition.Creature("Witness fixture", "{1}", 1, 4).WithSubtype(subtype).Build();
        return (Permanent)game.Place(controller, (Card)DefinitionBuild.Build(witness, controller));
    }

    internal static async Task VerifyAttack(TestGame game, Player controller, Player foe, Permanent source,
        bool fires, int counters, Action? respond = null, params Permanent[] companions)
    {
        var placement = game.Record<CounterAddedEvent>();
        var declarations = game.Record<CreatureAttacksEvent>();
        source.ClearSummoningSickness();
        foreach (var companion in companions) companion.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(source, foe), .. companions.Select(card => new AttackerDeclaration(card, foe))]));
        var priority = false;
        var before = source.Counters.Count(CounterType.Stun);
        game.Script(controller).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            priority = true;
            source.Counters.Count(CounterType.Stun).Should().Be(before);
            var stack = game.Services.Stack.GetAll();
            stack.Count().Should().Be(fires ? 1 : 0);
            if (fires) stack.Single().Controller.Should().BeSameAs(controller);
            respond?.Invoke();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(controller);

        priority.Should().BeTrue();
        declarations.Select(declaration => declaration.Attacker).Should().BeEquivalentTo(new[] { source }.Concat(companions));
        source.Counters.Count(CounterType.Stun).Should().Be(counters);
        var stun = placement.Where(e => e.CounterType == CounterType.Stun).ToArray();
        if (counters > before)
        {
            var added = stun.Should().ContainSingle().Which;
            added.Target.Should().BeSameAs(source);
            added.Amount.Should().Be(counters - before);
        }
        else stun.Should().BeEmpty();
        companions.Count(card => card.Counters.Count(CounterType.Stun) != 0).Should().Be(0);
    }
}

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class QualifiedAttackStunInAGameTests
{
    private const string CardName = "Pugnacious Hammerskull";
    private const string Family = "line.triggered";
    private const string Partition = TriggeredLineFamily.QualifiedAttackStun;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HammerskullCastsAndStunsItselfInAStrictPlayersGame(int seats)
    {
        CardPlayability.RefusedIn([CardName], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var source = (Permanent)game.Place(game.Alice, CardName, ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((6, 6));
        source.GetEffectiveSubtypes().Should().ContainSingle().Which.Should().Be(CardSubtype.Dinosaur);
        QualifiedAttackStunGame.Witness(game, game.Players[^1], CardSubtype.Dinosaur);
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: 1);
        source.IsTapped.Should().BeTrue();
        using var scope = game.Game.EnterScope();
        Fx.Untap(source).Should().BeFalse("the stun counter is removed in place of untapping");
        source.Counters.Count(CounterType.Stun).Should().Be(0);
        source.IsTapped.Should().BeTrue();
        Fx.Untap(source).Should().BeTrue();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheTakerQualifiesTheAttackAndTheSameObjectIsStunnedAfterAnotherTransfer()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(CardName);
        QualifiedAttackStunGame.Witness(game, table.Owner, CardSubtype.Dinosaur);
        var reference = source.Ref;
        var placement = game.Record<CounterAddedEvent>();
        Player? placedBy = null;
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == source && intent.Type == CounterType.Stun,
            (intent, _) =>
            {
                placedBy = intent.PutBy;
                return intent;
            }));

        await QualifiedAttackStunGame.VerifyAttack(game, table.You, table.Foe, source, fires: true, counters: 1,
            () => game.Services.Effects.Register(ControlEffects.Gain(source, table.Owner)));

        source.Ref.Should().Be(reference);
        source.Controller.Should().BeSameAs(table.Owner);
        placedBy.Should().BeSameAs(table.You);
        placement.Should().ContainSingle(e => e.Target == source && e.CounterType == CounterType.Stun && e.Controller == table.Owner);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatCanAttackPastTheOtherSeatsDinosaurs()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(CardName);
        foreach (var player in game.Players.Where(player => player != table.You))
            QualifiedAttackStunGame.Witness(game, player, CardSubtype.Dinosaur);
        await QualifiedAttackStunGame.VerifyAttack(game, table.You, table.Foe, source, fires: true, counters: 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task TheCopyCarriesTheConditionAndStunsTheCopiedObject()
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library);
        var table = Table.Of(game);
        var copy = table.Put(CardName);
        copy.IsToken.Should().BeTrue();
        await QualifiedAttackStunGame.VerifyAttack(game, table.You, table.Foe, copy, fires: true, counters: 1);
    }

    [Theory]
    [InlineData("leaves", 0)]
    [InlineData("returns", 0)]
    [InlineData("loses creature type", 1)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AWaitingTriggerOnlyStunsTheAttackingIncarnation(string response, int counters)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        var reference = source.Ref;
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: counters, () =>
        {
            if (response == "loses creature type")
                game.Services.Effects.Register(TypeEffects.NotACreature(source));
            else
            {
                game.Leave(source, ZoneType.Exile);
                if (response == "returns")
                    game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            }
        });
        if (response == "loses creature type") source.Ref.Should().Be(reference);
        else source.Ref.Should().NotBe(reference);
    }

    [Theory]
    [InlineData("Doubling Season", 2)]
    [InlineData("Solemnity", 0)]
    [InlineData("Hardened Scales", 1)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task StunPlacementUsesTheOrdinaryCounterReplacementPath(string replacement, int counters)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: counters);
    }

    [Theory]
    [InlineData("tapped", false)]
    [InlineData("token", false)]
    [InlineData("changeling", false)]
    [InlineData("gained subtype", false)]
    [InlineData("lost subtype", true)]
    [InlineData("stolen", true)]
    public async Task QualificationUsesAnotherPermanentsEffectiveSubtypeAndController(string witness, bool fires)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        using (game.Game.EnterScope())
        {
            if (witness == "token")
                TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Dinosaur", 3, 3, Subtypes: [CardSubtype.Dinosaur]),
                    game.Alice, game.Services.Zones);
            else if (witness == "changeling")
                game.Place(game.Alice, "Universal Automaton");
            else
            {
                var other = QualifiedAttackStunGame.Witness(game, game.Alice,
                    witness == "gained subtype" ? CardSubtype.Bird : CardSubtype.Dinosaur);
                if (witness == "tapped") Fx.Tap(other, game.Alice);
                if (witness == "gained subtype") game.Services.Effects.Register(TypeEffects.AddSubtype(other, CardSubtype.Dinosaur));
                if (witness == "lost subtype") game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(other));
                if (witness == "stolen") game.Services.Effects.Register(ControlEffects.Gain(other, game.Bob));
            }
        }

        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires, fires ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingTheDinosaursAfterDeclarationDoesNotRecheckTheQualification(bool startsWithDinosaur)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        var witness = game.Place(game.Alice, "Universal Automaton", startsWithDinosaur ? ZoneType.Battlefield : ZoneType.Hand);
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, !startsWithDinosaur, startsWithDinosaur ? 0 : 1,
            () =>
            {
                if (startsWithDinosaur) game.Leave(witness, ZoneType.Exile);
                else game.Services.Zones.MoveCard(witness, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            });
    }

    [Theory]
    [InlineData(StepStateType.BeginningOfCombat, true)]
    [InlineData(StepStateType.DeclareAttackers, false)]
    public async Task AnInstantChangesQualificationOnlyIfItResolvesBeforeTheDeclaration(StepStateType step, bool fires)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        var dinosaur = game.Place(game.Alice, "Universal Automaton");
        var charm = game.Place(game.Bob, "Archmage's Charm", ZoneType.Hand);
        game.Script(game.Bob).QueuePriorityAt(step, _ =>
        {
            game.AddMana(game.Bob, "UUU");
            game.Script(game.Bob).QueueMode(ArchmagesCharmFactory.ModeGainControl);
            game.Script(game.Bob).QueueTargets([dinosaur]);
            return new PriorityAction.CastSpell(charm, []);
        });

        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires, fires ? 1 : 0);

        charm.Zone.Should().Be(ZoneType.Graveyard);
        dinosaur.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    public async Task AnotherAttackerAndACounteredAbilityPlaceNoStunCounters()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        var other = QualifiedAttackStunGame.Witness(game, game.Alice, CardSubtype.Bird);
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, other, fires: false, counters: 0);
        source.Counters.Count(CounterType.Stun).Should().Be(0);

        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Bob, "1U");
            game.Script(game.Bob).QueueTargets([game.Services.Stack.Top!]);
            return new PriorityAction.CastSpell(counter, []);
        });
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: 0);
        counter.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ThePrintedFiringInANestedForkKeepsItsQualificationAndPlacesOnce()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(CardName);
        var witness = game.Place(game.Alice, "Universal Automaton", ZoneType.Hand);
        SandboxGame? fork = null;
        await QualifiedAttackStunGame.VerifyAttack(game, game.Alice, game.Bob, source, fires: true, counters: 1,
            () => fork = Copy(game.Game));
        fork.Should().NotBeNull();
        var child = Copy(fork!.Game);
        var copied = (Permanent)child.Game.Players[0].Zones.Battlefield.GetCards().Single(card => card.InstanceId == source.InstanceId);
        var childWitness = child.Game.Players[0].Zones.Hand.GetCards().Single(card => card.InstanceId == witness.InstanceId);
        using (child.Game.EnterScope())
            child.Game.Services.Zones.MoveCard(childWitness, ZoneType.Hand, ZoneType.Battlefield, child.Game.Players[0]);
        copied.Counters.Count(CounterType.Stun).Should().Be(0);
        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        copied.Counters.Count(CounterType.Stun).Should().Be(1);
        fork.Game.Services.Stack.GetAll().Should().ContainSingle();
        source.Counters.Count(CounterType.Stun).Should().Be(1);

        static SandboxGame Copy(Majik.Core.Game.Game original) =>
            SandboxGame.From(original.Players, new GameRandom(6300), _ => new ScriptedAgent { PlainAnswers = true },
                original.Services.Stack, original.Services.TurnState, EmbeddedCardRepository.Shared);
    }
}
