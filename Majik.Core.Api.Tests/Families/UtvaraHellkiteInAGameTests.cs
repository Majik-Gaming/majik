using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class AttackingSubtypeTokenGame
{
    internal static readonly TriggeredCreatureToken UtvaraToken = new(6, 6, ManaColor.Red, CardSubtype.Dragon, Flying: true);

    internal static (CardSubtype Attacker, TriggeredCreatureToken Token) Expectations(string printed)
    {
        const string prefix = "Whenever a ";
        const string between = " you control attacks, ";
        var at = printed.IndexOf(between, StringComparison.Ordinal);
        var attacker = Enum.Parse<CardSubtype>(printed[prefix.Length..at]);
        var token = TriggeredCreatureToken.Read(printed[(at + between.Length)..].TrimEnd('.'));
        return (attacker, token ?? throw new InvalidOperationException($"No token expectation for {printed}."));
    }

    internal static Task PlayReading(TestGame game, string printed, TriggeredAbilityDef? frame)
    {
        var (subtype, token) = Expectations(printed);
        var definition = CardDefinition.Creature("Fixture source", "", 3, 3).WithSubtypes(subtype);
        if (frame is not null) definition.WithAbility(frame);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        return PlayCard(game, game.Alice, game.Bob, source, subtype, token);
    }

    internal static Task PlayCard(TestGame game, Player you, Player foe, Permanent source, CardSubtype subtype,
        TriggeredCreatureToken token)
    {
        var one = Witness(game, you, subtype);
        var other = Witness(game, you, subtype == CardSubtype.Bird ? CardSubtype.Dragon : CardSubtype.Bird);
        Witness(game, foe, subtype);
        return Verify(game, you, source, [new(source, foe), new(one, foe), new(other, foe)],
            [source, one], token);
    }

    internal static Permanent Witness(TestGame game, Player controller, CardSubtype subtype) =>
        game.Place(controller, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture " + subtype, "", 2, 2).WithSubtypes(subtype).Build(), controller));

    internal static async Task Verify(TestGame game, Player you, Permanent source, AttackerDeclaration[] attacks,
        IReadOnlyList<Permanent> matching, TriggeredCreatureToken token, int perFiring = 1, Action? respond = null)
    {
        var initial = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Select(card => card.Ref).ToHashSet();
        var declared = game.Record<CreatureAttacksEvent>();
        foreach (var attack in attacks) attack.Attacker.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
        var priority = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            priority = true;
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Where(firing => ReferenceEquals(firing.Source, source)).ToArray();
            firings.Should().HaveCount(matching.Count);
            firings.Select(firing => firing.TriggeringObject!.Object).Should().BeEquivalentTo(matching.Select(card => card.Ref));
            foreach (var firing in firings)
            {
                firing.Controller.Should().BeSameAs(you);
                firing.SourceObject.Should().Be(source.Ref);
                firing.TriggeringObject!.Card.Should().BeSameAs(matching.Single(card => card.Ref == firing.TriggeringObject.Object));
            }
            NewTokens(you).Should().BeEmpty();
            respond?.Invoke();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        priority.Should().BeTrue();
        declared.Select(e => (e.Attacker, e.DefendingPlayerOrPlaneswalker)).Should()
            .BeEquivalentTo(attacks.Select(attack => (attack.Attacker, attack.DefendingPlayerOrPlaneswalker)));
        token.Compare(you, NewTokens(you), matching.Count * perFiring);
        game.Players.Where(player => player != you).SelectMany(NewTokens).Should().BeEmpty();

        IEnumerable<Permanent> NewTokens(Player player) => player.Zones.Battlefield.CardsView
            .OfType<Permanent>().Where(card => card.IsToken && !initial.Contains(card.Ref));
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class UtvaraHellkiteInAGameTests
{
    internal const string Utvara = "Utvara Hellkite";
    private const string Family = "line.triggered";
    private const string Partition = TriggeredLineFamily.AttackingSubtypeTokens;

    [Theory]
    [InlineData("\"", "\"", 0)]
    [InlineData("“", "”", 0)]
    [InlineData("\"", "\"", -1)]
    [InlineData("“", "”", 1)]
    public async Task OnlyTheOrdinaryAttackTriggerInAQuotedDuplicateCanFire(string open, string close, int position)
    {
        const string printed = "Whenever a Dragon you control attacks, create a 6/6 red Dragon creature token with flying.";
        var quote = $"Equipped creature has {open}Flying\n{printed}\nVigilance.{close}";
        var oracle = position switch
        {
            -1 => $"{printed}\n{quote}",
            1 => $"{quote}\n{printed}",
            _ => quote,
        };
        var row = new CardEntity { Name = "Fixture Equipment", TypeLine = "Artifact — Equipment", OracleText = oracle };
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(row.Name, "{2}")
            .WithSubtypes(CardSubtype.Equipment).Build(), game.Alice);
        var installed = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice, game.Players, game.Services.EventBus).ToArray();
        foreach (var ability in installed) source.AddAbility(ability);
        game.Place(game.Alice, source);

        var expectTrigger = position != 0;
        installed.Should().HaveCount(expectTrigger ? 1 : 0);
        var dragon = AttackingSubtypeTokenGame.Witness(game, game.Alice, CardSubtype.Dragon);
        await AttackingSubtypeTokenGame.Verify(game, game.Alice, source, [new(dragon, game.Carol)],
            expectTrigger ? [dragon] : [], AttackingSubtypeTokenGame.UtvaraToken);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStrictCommanderGameCastsUtvaraAndItFiresForEachDeclaredDragon(int seats)
    {
        const string commander = "Lathliss, Dragon Queen";
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Utvara], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Utvara, 1), new("Mountain", 98)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();

        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)game.Place(you, Utvara, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "6RR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Flying").Should().BeTrue();
        var changeling = (Permanent)game.Place(you, "Universal Automaton");
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(game.Alice, "Shivan Dragon");

        await AttackingSubtypeTokenGame.Verify(game, you, source,
            [new(source, game.Alice), new(changeling, seats == 4 ? game.Bob : game.Alice), new(bears, game.Alice)],
            [source, changeling], AttackingSubtypeTokenGame.UtvaraToken);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatReceivesBothTokensAfterAttackingTwoDifferentDefenders()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Utvara);
        var dragon = (Permanent)game.Place(table.You, "Shivan Dragon");
        var defenders = game.Players.Where(player => player != table.You).ToArray();
        foreach (var player in defenders) game.Place(player, "Shivan Dragon");

        await AttackingSubtypeTokenGame.Verify(game, table.You, source,
            [new(source, defenders[0]), new(dragon, defenders[1])], [source, dragon], AttackingSubtypeTokenGame.UtvaraToken);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ItsControllerAtDeclarationCreatesTheTokenAfterBothPermanentsChangeControl()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Utvara);
        var dragon = (Permanent)game.Place(table.You, "Shivan Dragon");
        var refAtAttack = dragon.Ref;
        game.Place(table.Owner, "Shivan Dragon");

        await AttackingSubtypeTokenGame.Verify(game, table.You, source, [new(dragon, table.Foe)], [dragon],
            AttackingSubtypeTokenGame.UtvaraToken, respond: () =>
            {
                game.Services.Effects.Register(ControlEffects.Gain(source, table.Owner));
                game.Services.Effects.Register(ControlEffects.Gain(dragon, table.Owner));
            });
        source.Controller.Should().BeSameAs(table.Owner);
        dragon.Controller.Should().BeSameAs(table.Owner);
        dragon.Ref.Should().Be(refAtAttack);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task TheCopyCarriesTheAbilityAndCountsItsOwnAttack()
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library);
        var table = Table.Of(game);
        var copy = table.Put(Utvara);
        copy.IsToken.Should().BeTrue();

        await AttackingSubtypeTokenGame.Verify(game, table.You, copy, [new(copy, table.Foe)], [copy],
            AttackingSubtypeTokenGame.UtvaraToken);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task LeavingAndReenteringDoesNotChangeWhichAttackFiredOrWhoGetsTheToken()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var sourceRef = source.Ref;
        var attackerRef = dragon.Ref;

        await AttackingSubtypeTokenGame.Verify(game, game.Alice, source, [new(dragon, game.Bob)], [dragon],
            AttackingSubtypeTokenGame.UtvaraToken, respond: () =>
            {
                game.Leave(source, ZoneType.Exile);
                game.Leave(dragon, ZoneType.Exile);
                game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
                game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            });

        source.Ref.Should().NotBe(sourceRef);
        dragon.Ref.Should().NotBe(attackerRef);
        source.Controller.Should().BeSameAs(game.Bob);
        dragon.Controller.Should().BeSameAs(game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task EachSeparateFiringUsesTokenCreationReplacements()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var source = Table.Of(game).Put(Utvara);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");

        await AttackingSubtypeTokenGame.Verify(game, game.Alice, source, [new(source, game.Bob), new(dragon, game.Bob)],
            [source, dragon], AttackingSubtypeTokenGame.UtvaraToken, perFiring: 2);
    }

    [Fact]
    public async Task OnlyTheCurrentSubtypeAndTheFiringControllersAttackerQualify()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var gained = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var lost = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        game.Services.Effects.Register(TypeEffects.AddSubtype(gained, CardSubtype.Dragon));
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(lost));

        await AttackingSubtypeTokenGame.Verify(game, game.Alice, source, [new(gained, game.Bob), new(lost, game.Bob)],
            [gained], AttackingSubtypeTokenGame.UtvaraToken, respond: () =>
            {
                game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(gained));
                game.Services.Effects.Register(TypeEffects.AddSubtype(lost, CardSubtype.Dragon));
            });
    }

    [Fact]
    public async Task ADragonControlledByAnOpponentDoesNotFireUtvarasAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var dragon = (Permanent)game.Place(game.Bob, "Shivan Dragon");

        await AttackingSubtypeTokenGame.Verify(game, game.Bob, source, [new(dragon, game.Alice)], [], AttackingSubtypeTokenGame.UtvaraToken);
    }

    [Fact]
    public async Task AGrantedFrameBelongsToItsBearerAndItsFiringSurvivesWhenTheGrantEnds()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var dragon = (Permanent)game.Place(you, "Shivan Dragon");
        var row = EmbeddedCardRepository.Shared.GetByName(Utvara)!;
        var family = new TriggeredLineFamily();
        var frame = TriggeredLineFamily.Frame(family.Read(row, row.OracleText!.Split('\n')[1])!)!;
        var grant = AbilityEffects.Gains(bearer, GrantedAbility.Triggered("Attacking Dragon", target =>
            frame.Build(target, target.Controller!)), untilEndOfTurn: false);
        game.Services.Effects.Register(grant);
        game.Services.Effects.SyncAbilityGrants();
        bearer.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);
        game.Services.Effects.Register(ControlEffects.Gain(bearer, you));

        await AttackingSubtypeTokenGame.Verify(game, you, bearer, [new(dragon, game.Alice)], [dragon],
            AttackingSubtypeTokenGame.UtvaraToken, respond: () => game.Services.Effects.Unregister(grant));

        bearer.Abilities.OfType<TriggeredAbility>().Should().BeEmpty();
    }

    [Fact]
    public async Task AReversedAttackProposalDoesNotFireTheAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        game.Place(game.Bob, "Propaganda");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Wastes");
        var declared = game.Record<CreatureAttacksEvent>();
        var reversals = game.Record<DeclarationReversedEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        script.QueueAttackers(CombatPlan.None);
        script.QueueYesNo(true);
        var payments = 0;
        script.QueueMana(_ => { payments++; return PaymentAnswer.Cancelled; });

        await game.RunTurnAsync(game.Alice);

        payments.Should().Be(1);
        reversals.Should().ContainSingle();
        declared.Should().BeEmpty();
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().NotContain(card => card.IsToken);
    }

    [Fact]
    public void AFilteredRegistrationAddsNoAllocationWhenAnotherPlayerAttacks()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Shivan Dragon");
        var attack = new CreatureAttacksEvent(attacker, game.Alice);
        var bus = game.Services.EventBus;
        var before = Measure();
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)),
            new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var ability = frame.Build(source, game.Alice);
        game.Services.Triggers.RegisterTriggeredAbility(ability);

        Measure().Should().Be(before);
        game.Services.Triggers.PendingCount.Should().Be(0);

        long Measure()
        {
            for (var i = 0; i < 128; i++) bus.Publish(attack);
            // Use the steady-state floor so one-time runtime setup does not affect the comparison.
            var least = long.MaxValue;
            for (var sample = 0; sample < 3; sample++)
            {
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 20_000; i++) bus.Publish(attack);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - bytes);
            }
            return least;
        }
    }

    [Fact]
    public async Task ADragonPutIntoCombatIsNotDeclaredAndCreatesNoSecondToken()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        LiveAttack.Declare(game.Alice, game.Bob, bears);
        var declared = game.Record<CreatureAttacksEvent>();
        var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null);
        var spec = new TokenFactory.TokenSpec("Dragon Token", 1, 1, Subtypes: [CardSubtype.Dragon]);

        var joined = (await EntersAttacking.CreateTokensAsync(context, game.Alice, spec, against: game.Bob)).Single();

        LiveAttack.DefenderOf(joined).Should().BeSameAs(game.Bob);
        declared.Should().BeEmpty();
        game.Services.Triggers.WaitingOrDelayed.Should().NotContain(firing => ReferenceEquals(firing.Source, source));
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).Should().Equal(joined);
    }

    [Fact]
    public async Task TheSameDragonCanFireOnceInEachOfTwoCombats()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var celebrant = (Permanent)game.Place(game.Alice, "Combat Celebrant");
        var declared = game.Record<CreatureAttacksEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(celebrant, game.Bob), new(dragon, game.Bob)]));
        script.QueueYesNo(true);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        declared.Select(e => e.Attacker).Should().Equal(celebrant, dragon, dragon);
        AttackingSubtypeTokenGame.UtvaraToken.Compare(game.Alice,
            game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken), 2);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARealAttackFiringRetainsItsExactAttackerInWaitingAndStackedNestedForks(bool stacked)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Utvara);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        var named = dragon.Ref;
        SandboxGame? fork = null;
        if (!stacked)
            game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => fork = Copy(game.Game));
        await AttackingSubtypeTokenGame.Verify(game, game.Alice, source, [new(dragon, game.Bob)], [dragon],
            AttackingSubtypeTokenGame.UtvaraToken, respond: () =>
            {
                if (stacked) fork = Copy(game.Game);
            });

        fork.Should().NotBeNull();
        var child = Copy(fork!.Game);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? copy.Game.Services.Stack.Top! : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.TriggeringObject!.Object.Should().Be(named);
            firing.TriggeringObject.Card.Should().BeSameAs(copy.State.CardMap[dragon.InstanceId]);
            firing.Source.Should().BeSameAs(copy.State.CardMap[source.InstanceId]);
            firing.Controller.Should().BeSameAs(copy.Game.Players[0]);
        }

        using (child.UncheckedDriver.Open()) await child.UncheckedDriver.PriorityRoundAsync();
        fork.Game.Services.Stack.Count.Should().Be(stacked ? 1 : 0);
        fork.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
        AttackingSubtypeTokenGame.UtvaraToken.Compare(child.Game.Players[0],
            child.Game.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken), 1);

        static SandboxGame Copy(Majik.Core.Game.Game original) =>
            SandboxGame.From(original.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                original.Services.Stack, original.Services.TurnState, EmbeddedCardRepository.Shared);
    }
}
