using System.Globalization;
using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik.project#124 — the family of an instant's or sorcery's printed line
/// that is wholly "[This spell] deals N damage to any target." (CR 115.4,
/// 120.3). Every card with a definition that prints the line is cast in a
/// real game at each kind of target: a player loses N life, its caster too;
/// a creature has N damage marked and dies of lethal damage; a planeswalker
/// loses N loyalty; a land or an artifact that is no creature is no target.
/// Bee Sting also removes defense counters from a battle at a three-seat table.
/// The spell is the source of the damage. The citation is
/// <c>family:damage-to-any-target(3)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("damage-to-any-target")]
public sealed class DamageToAnyTargetLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("damage-to-any-target");

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [InlineData("Bee Sting", 2, "{3}{G}")]
    [InlineData("Cinder Storm", 7, "{6}{R}")]
    [InlineData("Cleansing Screech", 4, "{4}{R}")]
    [InlineData("Fire Ambush", 3, "{1}{R}")]
    [InlineData("Gin'tak Charge", 2, "{R}")]
    [InlineData("Scorching Spear", 1, "{R}")]
    [InlineData("Unyaro Bee Sting", 2, "{3}{G}")]
    [InlineData("Zuko's Offense", 2, "{R}")]
    public async Task TheGeneratedSpellIsPlayableAtBothTableSizes(string name, int amount, string cost)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([name], repo, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn([name], repo, seats: 3).Should().BeEmpty();

        using var game = new TestGame(alice: new(Deck: [name]), carol: new(), playersGame: true);
        var card = game.Alice.Zones.Library.GetCards().OfType<Card>().Should().ContainSingle().Subject;
        card.ManaCost.ToString().Should().Be(cost);
        card.Definition.Should().NotBeNull();
        var spell = card.Definition!.Faces.Should().ContainSingle().Which.Spell!;
        spell.Targets.Should().Equal(TargetSpec.AnyTarget());
        spell.Effect.Should().Be(new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)));
        game.Place(game.Alice, card, ZoneType.Hand);
        game.AddMana(game.Alice, SpellLines.Mana(cost));

        (await game.CastAsync(game.Alice, card, game.Carol)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 20, 20 - amount));
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(50)]
    [InlineData(100)]
    public async Task BeeStingOffersTheBattleAndRemovesTwoDefenseCounters(int candidates)
    {
        using var game = new TestGame(carol: new());
        game.Script(game.Bob).QueueChoice(_ => [game.Alice]);
        var battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        battle.ChangeController(game.Carol);
        var others = Enumerable.Range(0, candidates - game.Players.Count - 1)
            .Select(_ => game.Place(game.Carol, "Wall of Stone")).ToArray();
        game.Place(game.Bob, "Lotus Petal");
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName("Bee Sting")!);
        var defense = battle.Counters.Count(CounterType.Defense);
        defense.Should().BeGreaterThanOrEqualTo(3);
        var hits = game.Record<DamageDealtEvent>();

        (await game.CastAsync(game.Alice, card, battle)).Should().BeTrue();
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.Description, request.MinTargets, request.MaxTargets).Should().Be(("any target", 1, 1));
        request.LegalCandidates.Should().BeEquivalentTo((object[])[.. game.Players, battle, .. others]);
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Subject;
        (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((card, battle, 2));
        battle.Counters.Count(CounterType.Defense).Should().Be(defense - 2, "CR 120.3h");
        battle.Zone.Should().Be(ZoneType.Battlefield);
        battle.MarkedDamage.Should().Be(0);
        game.Players.Should().OnlyContain(p => p.LifeTotal == 20);
    }

    [Fact]
    public async Task TheCopyCanChooseABattleWhileTheBlinkedOriginalTargetIsIllegal()
    {
        using var game = new TestGame(carol: new());
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName("Bee Sting")!);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var incarnation = wall.Ref;
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan // Lightshield Array");
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        var hits = game.Record<DamageDealtEvent>();

        (await game.CastAsync(game.Alice, card, wall)).Should().BeTrue();
        (await game.CastAsync(game.Bob, reverberate, game.Services.Stack.Top!, battle)).Should().BeTrue();
        game.Leave(wall, ZoneType.Exile);
        game.Enter(game.Bob, wall);
        await game.ResolveAsync();

        wall.Ref.Should().NotBe(incarnation, "CR 400.7");
        wall.MarkedDamage.Should().Be(0, "CR 608.2b");
        var hit = hits.Should().ContainSingle("only the retargeted copy deals damage (CR 707.10)").Subject;
        (hit.TargetCard, hit.Amount).Should().Be((battle, 2));
        battle.Counters.Count(CounterType.Defense).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BeeStingUsesPreventionAndRedirection(bool redirect)
    {
        using var game = new TestGame(carol: new());
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName("Bee Sting")!);
        if (redirect)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => intent.TargetPlayer == game.Bob,
                (intent, _) => intent with { TargetPlayer = game.Carol }, tag: "redirect to Carol"));
        else
            game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var hits = game.Record<DamageDealtEvent>();

        (await game.CastAsync(game.Alice, card, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Subject;
        (hit.SourceCard, hit.TargetPlayer, hit.Amount).Should().Be((card, redirect ? game.Carol : game.Bob, redirect ? 2 : 1));
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be(redirect ? (20, 20, 18) : (20, 19, 20));
    }

    [Fact]
    public async Task NestedForksOrderTheShieldAndDoublingIndependently()
    {
        using var game = new TestGame(carol: new());
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName("Bee Sting")!);
        game.Place(game.Bob, "Furnace of Rath");
        var wall = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var shield = new PreventNextNDamageToCreatureShield(wall, 1);
        game.Services.Replacements.Register(shield);
        (await game.CastAsync(game.Alice, card, wall)).Should().BeTrue();

        var fork = Fork(game.Game, 0);
        var nested = Fork(fork.Game, 1);
        var forkWall = (Permanent)fork.State.CardMap[wall.InstanceId];
        var nestedWall = (Permanent)nested.State.CardMap[wall.InstanceId];
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        (wall.MarkedDamage, forkWall.MarkedDamage, nestedWall.MarkedDamage).Should().Be((0, 0, 3));
        fork.Game.Services.Stack.Count.Should().Be(1);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        (wall.MarkedDamage, forkWall.MarkedDamage, nestedWall.MarkedDamage).Should().Be((0, 2, 3));
        shield.RemainingPool.Should().Be(1);
        game.Services.Stack.Count.Should().Be(1);

        static SandboxGame Fork(Majik.Core.Game.Game parent, int order)
        {
            var fork = SandboxGame.From(parent.Players, new GameRandom(6421), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueReplacementOrder(order);
                return script;
            }, parent.Services.Stack, parent.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            return fork;
        }
    }

    [Fact]
    public async Task TheTargetOfferRefreshesAfterASeatDepartsAndTheCastReplays()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Bee Sting"], Battlefield: ["Forest", "Forest", "Forest", "Forest"]),
            new Seat(Battlefield: ["Wall of Stone"]), new Seat(Battlefield: ["Wall of Stone"]));

        var table = Position();
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, "Bee Sting");
        var survivor = table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        var leaving = table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone");
        var original = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(original.Add);
        table.PreferTargets.Add(survivor.InstanceId);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || !prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            departure = game.ConcedeAsync(table.Carol.Id);
            return true;
        };
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (card.Zone == ZoneType.Graveyard && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                saved ??= game.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull();
        await departure!;
        var offers = table.Prompts.Where(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))).ToArray();
        offers.Should().HaveCount(2);
        offers[0].Candidates.Should().Contain(c => c.InstanceId == leaving.InstanceId);
        offers[1].Candidates.Should().NotContain(c => c.InstanceId == leaving.InstanceId);
        offers[1].PlayerCandidates.Should().NotContain(p => p.Id == table.Carol.Id);
        saved.Should().NotBeNull();
        var dealt = original.Should().ContainSingle().Subject;
        (dealt.SourceInstanceId, dealt.TargetInstanceId, dealt.Amount).Should().Be((card.InstanceId, survivor.InstanceId, 2));
        var hits = new List<DamageDealtEvent>();
        using var restored = await GameFacade.FromSnapshot(saved!, () => Position().Facade,
            onFacadeCreated: f => f.EventBus.Subscribe<DamageDealtEvent>(hits.Add)).WaitAsync(HangGuard.Bound);
        var wall = restored.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Subject;
        wall.MarkedDamage.Should().Be(2);
        restored.Seats[2].HasLost.Should().BeTrue();
        restored.Seats[2].Zones.Battlefield.GetCards().Should().BeEmpty();
        var replayedCard = restored.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Bee Sting").Subject;
        var hit = hits.Should().ContainSingle().Subject;
        (hit.SourceInstanceId, hit.TargetInstanceId, hit.Amount).Should().Be((replayedCard.InstanceId, wall.InstanceId, 2));
    }

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new DamageToAnyTargetLinesInAGameTests().EveryDamageToAnyTargetLine_DealsItsDamageToThePlayerCreatureOrPlaneswalkerTargeted(name),
        containedFaults: true);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task EveryDamageToAnyTargetLine_DealsItsDamageToThePlayerCreatureOrPlaneswalkerTargeted(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        var n = int.Parse(line.Parameters, CultureInfo.InvariantCulture);

        // A card may go on to draw, so its caster has a library. A player: the opponent, and the caster.
        foreach (var self in new[] { false, true })
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
            var card = Held(game, row);
            var target = self ? game.Alice : game.Bob;
            var damage = game.Record<DamageDealtEvent>();
            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast at a player ({CardImplementation.RefusalOf(card)?.Reason})");
            await game.ResolveAsync();
            var dealt = damage.Should().ContainSingle($"{name} deals damage once").Subject;
            dealt.SourceCard.Should().BeSameAs(card, "the spell is the source of the damage (CR 608.2h)");
            dealt.TargetPlayer.Should().Be(target);
            dealt.Amount.Should().Be(n);
            dealt.DamageType.Should().Be(DamageType.Spell);
            target.LifeTotal.Should().Be(20 - n, $"{n} damage to a player makes that player lose {n} life (CR 120.3a)");
            (self ? game.Bob : game.Alice).LifeTotal.Should().Be(20);
            SpellLines.HasResolved(game, card, row);
        }

        // A creature: damage is marked on it (CR 120.3e); lethal damage destroys it (CR 704.5g).
        foreach (var creature in new[] { "Wall of Stone", "Grizzly Bears" })
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
            var card = Held(game, row);
            var target = (Permanent)game.Place(game.Bob, creature);
            var bystander = (Permanent)game.Place(game.Bob, "Hill Giant");
            var damage = game.Record<DamageDealtEvent>();
            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast at a creature");
            await game.ResolveAsync();
            damage.Should().ContainSingle().Which.Should().Match<DamageDealtEvent>(d => ReferenceEquals(d.TargetCard, target) && d.Amount == n);
            if (n >= target.GetEffectiveToughness())
                target.Zone.Should().Be(ZoneType.Graveyard, $"{n} damage is lethal to {creature} (CR 704.5g)");
            else
            {
                target.Zone.Should().Be(ZoneType.Battlefield);
                target.MarkedDamage.Should().Be(n, $"{n} damage is marked on {creature} (CR 120.3e)");
            }
            bystander.MarkedDamage.Should().Be(0, "only the target is dealt damage");
            (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20));
        }

        // A planeswalker: that many loyalty counters are removed (CR 120.3c).
        using (var game = new TestGame(alice: new(Deck: ScenarioKit.Library)))
        {
            var card = Held(game, row);
            var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
            var loyalty = walker.GetEffectiveLoyalty()!.Value;
            loyalty.Should().Be(6);
            (await game.CastAsync(game.Alice, card, walker)).Should().BeTrue($"{name} is cast at a planeswalker");
            await game.ResolveAsync();
            if (n >= loyalty) walker.Zone.Should().Be(ZoneType.Graveyard, "a planeswalker with no loyalty is put into the graveyard (CR 704.5i)");
            else walker.GetEffectiveLoyalty().Should().Be(loyalty - n, $"{n} damage removes {n} loyalty counters (CR 120.3c)");
            game.Bob.LifeTotal.Should().Be(20);
        }

        // "Any target" is a creature, player, planeswalker or battle (CR 115.4): nothing else.
        foreach (var other in new[] { "Forest", "Lotus Petal" })
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
            var card = Held(game, row);
            var target = (Permanent)game.Place(game.Bob, other);
            SpellLines.WasRefused(game, card, await game.CastAsync(game.Alice, card, target), $"{other} is not a target for {name} (CR 115.4)");
            target.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    // The card in hand with its mana, and what its additional cost takes (CR 601.2b, 601.2h).
    private static Card Held(TestGame game, CardEntity row)
    {
        var fodder = row.Name switch
        {
            "Goblin Grenade" => "Goblin Piker",
            "Shard Volley" => "Mountain",
            "Shrapnel Blast" => "Ornithopter",
            _ => null,
        };
        if (fodder is not null) game.Place(game.Alice, fodder);
        return SpellLines.InHandWithItsMana(game, row);
    }
}
