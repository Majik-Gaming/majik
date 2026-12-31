using System.Text.Json;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Rules;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Uses printed cards as fixtures for ban and bot games.")]
[OwnCardRows("The ban follows its permanent and expires at the printed time at two and four seats.")]
public sealed class PermanentBanProofInAGameTests
{
    public static TheoryData<string> Cards() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null)
            .Where(card => PermanentBanGame.AuraLine(card) is { } line && new StaticCombatRestrictionFamily().Read(card, line) is not null
                || Majik.Core.CardText.PrintedLines.Of(card).Any(line => PermanentBanGame.IsDetain(line.Text)))
            .Select(card => card.Name)];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ThePrintedBanWorksForTwoAndFourSeats(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var aura = PermanentBanGame.AuraLine(card);
        foreach (var seats in new[] { 2, 4 })
        {
            using var table = Table.SeatAtLeast(seats);
            if (aura is not null) await PermanentBanGame.PlayAura(name, aura, Variant.Plain);
            else await PermanentBanGame.PlayDetain(name, Majik.Core.CardText.PrintedLines.Of(card).Single(line => PermanentBanGame.IsDetain(line.Text)).Text, Variant.Plain);
        }
    }

    [Fact]
    public async Task ADetainedCreaturesManaAbilityStaysLockedAcrossSaveAndReplay()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Lyev Decree"], Battlefield: ["Plains", "Plains"]),
            new Seat(Battlefield: ["Devoted Druid"]));

        var table = Position();
        using var original = table.Facade;
        table.KeepOpeningHands = true;
        var druid = Assert.IsAssignableFrom<Permanent>(table.In(table.Bob, ZoneType.Battlefield, "Devoted Druid"));
        var spell = table.In(table.Alice, ZoneType.Hand, "Lyev Decree");
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && original.Game.Services.Effects.HasActivationRestriction(druid))
                saved ??= original.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() =>
        {
            table.TargetOrder.Enqueue(druid.InstanceId);
            return LiveTable.Cast(spell);
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);

        var copy = Assert.IsAssignableFrom<Permanent>(Assert.Single(restored.Bob.Zones.Battlefield.CardsView,
            card => card.Name == "Devoted Druid"));
        var mana = Assert.Single(copy.Abilities.OfType<IManaAbility>());
        Assert.True(ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana));
        Assert.True(restored.Game.Services.Effects.HasRestriction(copy, CombatRestriction.CannotAttack));
        Assert.True(restored.Game.Services.Effects.HasRestriction(copy, CombatRestriction.CannotBlock));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOptionalDetainResolvesWithNoTargetsOrWithTheSurvivingTarget(bool chooseTwo)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        var first = PermanentBanGame.Druid(game, game.Bob);
        var second = PermanentBanGame.Druid(game, game.Carol);
        var card = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets(chooseTwo ? [first, second] : []);
        Assert.True(await game.CastAsync(game.Alice, card));
        if (chooseTwo) game.Leave(first, ZoneType.Exile);
        var receipts = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();

        Assert.Equal(chooseTwo, game.Services.Effects.HasActivationRestriction(second));
        Assert.False(game.Services.Effects.HasActivationRestriction(first));
        var action = Assert.Single(receipts, receipt => receipt.Action == KeywordActionFamilies.Detain);
        if (chooseTwo) Assert.Same(second, Assert.Single(action.Objects));
        else Assert.Empty(action.Objects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetainEndsAtTheNextTurnOfItsControllerIncludingAnExtraTurn(bool leaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var target = PermanentBanGame.Druid(game, game.Bob);
        var source = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();

        Assert.True(game.Services.Effects.HasActivationRestriction(target));
        var states = new List<(Player Seat, bool Detained)>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(turn =>
            states.Add((turn.Player, game.Services.Effects.HasActivationRestriction(target))));
        if (leaves)
        {
            game.Game.Leave([game.Alice], LeaveReason.Conceded);
            await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 4);
            Assert.Equal([true, false], states.Select(state => state.Detained));
        }
        else
        {
            game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
            await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 3);
            Assert.Equal((game.Alice, false), Assert.Single(states));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADetainWaitsForAnActualTurnAfterARegularOrExtraTurnIsSkipped(bool skipExtra)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var target = PermanentBanGame.Druid(game, game.Bob);
        var decree = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Alice, decree));
        await game.ResolveAsync();

        game.Services.ExtraTurns.SkipNextTurn(game.Alice);
        game.Services.ExtraTurns.EnqueueExtraTurn(skipExtra ? game.Alice : game.Bob);
        var starts = new List<(Player Player, bool Detained)>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(turn =>
            starts.Add((turn.Player, game.Services.Effects.HasActivationRestriction(target))));

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: skipExtra ? 4 : 7);
        (Player Player, bool Detained)[] expected = skipExtra
            ? [(game.Carol, true), (game.Alice, false)]
            : [(game.Bob, true), (game.Carol, true), (game.Bob, true), (game.Carol, true), (game.Alice, false)];
        Assert.Equal(expected, starts);
    }

    [Fact]
    public async Task DetainStopsAnAbilityThatAnotherSeatCouldActivate()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var draw = Assert.Single(DefinitionBuild.Build(CardDefinition.Artifact("Shared draw fixture", "{1}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Life(1)), default,
                new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime)).Build(), game.Bob).Abilities.OfType<ActivatedAbility>());
        var shared = new ActivatedAbility(target, game.Bob, costs: draw.Costs, effects: draw.Effects) { AnyPlayerMayActivate = true };
        target.AddAbility(shared);

        void CheckOffer(Player player, bool available)
        {
            var context = game.Context(player);
            Assert.Equal(available, PriorityKinds.Build(context).Contains(typeof(ActivateAbilityCommand)));
            Assert.Equal(available, PriorityLegalActions.Build(context).ActivatableAbilities
                .Any(ability => ability.AbilityId == shared.Id));
            Assert.Equal(available, OfferedPriorityActions.For(context).OfType<PriorityAction.ActivateAbility>()
                .Any(action => action.Ability.Id == shared.Id));
        }

        CheckOffer(game.Carol, available: true);
        // CR 113.8, 602.2a: it is Carol's ability. She pays for it, and "you" is Carol.
        Assert.True(await game.ActivateAsync(game.Carol, shared));
        Assert.Same(game.Carol, Assert.Single(game.Services.Stack.GetAll()).Controller);
        await game.ResolveAsync();
        Assert.Equal((19, 1), (game.Carol.LifeTotal, game.Carol.Zones.Hand.CardsView.Count));
        Assert.Equal((20, 0), (game.Bob.LifeTotal, game.Bob.Zones.Hand.CardsView.Count));

        var decree = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Alice, decree));
        await game.ResolveAsync();

        CheckOffer(game.Carol, available: false);
        Assert.False(await game.ActivateAsync(game.Carol, shared));
        CheckOffer(game.Bob, available: false);
        await game.RunTurnAsync(game.Alice, turn: 2);
        CheckOffer(game.Carol, available: true);
        Assert.True(await game.ActivateAsync(game.Carol, shared));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALockedArtifactLandPaysForNothing(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var land = (Permanent)game.Place(foe, "Seat of the Synod");
        var spell = game.Place(foe, "Opt", ZoneType.Hand);
        game.SetTurn(foe);
        Assert.Contains(spell.InstanceId, PriorityLegalActions.Build(game.Context(foe)).CastableCardIds);

        game.SetTurn(game.Alice);
        await Enchant(game, "Encrust", land);
        game.SetTurn(foe);
        var legal = PriorityLegalActions.Build(game.Context(foe));
        Assert.DoesNotContain(spell.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(legal.ActivatableAbilities, ability => ability.PermanentInstanceId == land.InstanceId);
        // CR 605.3a: neither the automatic payment of a spell nor the player's own command gets mana from it.
        Assert.False(await game.CastAsync(foe, spell));
        Assert.False(await game.ActAsync(foe, new PriorityAction.ActivateManaAbility(land,
            Assert.Single(land.Abilities.OfType<IManaAbility>()))));
        Assert.False(land.IsTapped);
    }

    [Theory]
    [InlineData("Arrest", false)]
    [InlineData("Faith's Fetters", true)]
    [InlineData("Realmbreaker's Grasp", true)]
    [InlineData("Intercessor's Arrest", true)]
    public async Task AnAnimatedLandGivesManaOnlyUnderABanThatExemptsMana(string aura, bool givesMana)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        forest.ClearSummoningSickness();
        game.Services.Effects.Register(TypeEffects.AddType(forest, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(forest, 2, 2));
        var spell = game.Place(game.Bob, "Llanowar Elves", ZoneType.Hand);
        game.SetTurn(game.Alice);
        await Enchant(game, aura, forest);

        game.SetTurn(game.Bob);
        Assert.Equal(givesMana, PriorityLegalActions.Build(game.Context(game.Bob)).CastableCardIds.Contains(spell.InstanceId));
        Assert.Equal(givesMana, await game.CastAsync(game.Bob, spell));
        Assert.Equal(givesMana, forest.IsTapped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBanStaysWithTheObjectThroughTheftAndPhasingAndEndsWhenItLeaves(bool aura)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var druid = PermanentBanGame.Druid(game, game.Bob);
        if (aura) await Enchant(game, "Arrest", druid);
        else await Detain(game, game.Alice, druid);

        game.Services.Effects.Register(ControlEffects.Gain(druid, game.Carol));
        Assert.Same(game.Carol, druid.Controller);
        druid.ClearSummoningSickness();
        game.SetTurn(game.Carol);
        PermanentBanGame.AssertBan(game, druid, attack: true, block: true, stopsMana: true);
        Assert.DoesNotContain(PriorityLegalActions.Build(game.Context(game.Carol)).ActivatableAbilities,
            ability => ability.PermanentInstanceId == druid.InstanceId);

        // CR 702.26d: the same permanent phases in. CR 400.7: the card that returns is another object.
        druid.SetPhasedStatus(new(game.Carol.Id));
        druid.SetPhasedStatus(null);
        PermanentBanGame.AssertBan(game, druid, attack: true, block: true, stopsMana: true);
        game.Leave(druid, ZoneType.Exile);
        game.Services.Zones.MoveCard(druid, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        PermanentBanGame.AssertBan(game, druid, attack: false, block: false, stopsMana: false, stopsAbility: false);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task UpToTwoDetainsWhatIsStillALegalTarget(int chosen, bool oneLeaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        Permanent[] druids = [PermanentBanGame.Druid(game, game.Bob), PermanentBanGame.Druid(game, game.Players[^1])];
        game.SetTurn(game.Alice);
        var decree = game.Place(game.Alice, "Lyev Decree", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([.. druids.Take(chosen)]);
        Assert.True(await game.CastAsync(game.Alice, decree));
        if (oneLeaves)
        {
            game.Leave(druids[0], ZoneType.Exile);
            game.Services.Zones.MoveCard(druids[0], ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        await game.ResolveAsync();
        // CR 608.2b: the target that is another object now is untouched, the other one is detained.
        for (var i = 0; i < druids.Length; i++)
        {
            var banned = i < chosen && !(oneLeaves && i == 0);
            PermanentBanGame.AssertBan(game, druids[i], attack: banned, block: banned, stopsMana: banned, stopsAbility: banned);
        }
    }

    [Fact]
    public async Task LaviniaDetainsWhatIsThereAsHerAbilityResolves()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        var early = PermanentBanGame.Druid(game, game.Bob);
        game.Enter(game.Alice, "Lavinia of the Tenth");
        game.Leave(early, ZoneType.Exile);
        game.Services.Zones.MoveCard(early, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        var before = PermanentBanGame.Druid(game, game.Players[^1]);
        await game.ResolveAsync();
        var after = PermanentBanGame.Druid(game, game.Bob);

        // CR 611.2c: the group is fixed as the ability resolves.
        PermanentBanGame.AssertBan(game, early, attack: true, block: true, stopsMana: true);
        PermanentBanGame.AssertBan(game, before, attack: true, block: true, stopsMana: true);
        PermanentBanGame.AssertBan(game, after, attack: false, block: false, stopsMana: false, stopsAbility: false);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DetainmentSpellFreesItsOldCreatureAsItLocksTheNew(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var old = PermanentBanGame.Druid(game, game.Bob);
        var next = PermanentBanGame.Druid(game, game.Players[^1]);
        game.SetTurn(game.Alice);
        await Enchant(game, "Detainment Spell", old);
        PermanentBanGame.AssertBan(game, old, attack: false, block: false, stopsMana: true);

        var aura = Assert.Single(old.Attachments);
        game.AddMana(game.Alice, "1W");
        game.Script(game.Alice).QueueTargets([next]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        PermanentBanGame.AssertBan(game, old, attack: false, block: false, stopsMana: true);
        await game.ResolveAsync();
        PermanentBanGame.AssertBan(game, old, attack: false, block: false, stopsMana: false, stopsAbility: false);
        PermanentBanGame.AssertBan(game, next, attack: false, block: false, stopsMana: true);
    }

    [Fact]
    public async Task TwoDetainsEndEachAtTheTurnOfTheirOwnPlayer()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 3);
        using var scope = game.Game.EnterScope();
        var druid = PermanentBanGame.Druid(game, game.Bob);
        await Detain(game, game.Alice, druid);
        await Detain(game, game.Carol, druid);
        await game.RunTurnAsync(game.Alice, turn: 2);
        PermanentBanGame.AssertBan(game, druid, attack: true, block: true, stopsMana: true);
        await game.RunTurnAsync(game.Carol, turn: 3);
        PermanentBanGame.AssertBan(game, druid, attack: false, block: false, stopsMana: false, stopsAbility: false);
    }

    [Fact]
    public async Task AnAttackerLockedInCombatStillDealsItsDamage()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        giant.ClearSummoningSickness();
        var binding = (Permanent)game.Place(game.Alice, "Lawmage's Binding", ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Plains", "Island" }) game.Place(game.Alice, land);
        game.Script(game.Bob).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration(giant, game.Alice)]));
        game.Script(game.Alice).QueueTargets([giant]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ => new PriorityAction.CastSpell(binding, []));
        await game.RunTurnAsync(game.Bob, turn: 2);

        // CR 508.1c: the ban is asked only as attackers are declared.
        Assert.Same(giant, binding.AttachedTo);
        Assert.True(game.Services.Effects.HasActivationRestriction(giant));
        Assert.Equal(17, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Black Knight", true, false)]
    [InlineData("Devoted Druid", true, true)]
    [InlineData("Devoted Druid", false, false)]
    public async Task PrisonTermMovesOnlyToACreatureItCanEnchant(string next, bool accepts, bool moves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        using var scope = game.Game.EnterScope();
        var druid = PermanentBanGame.Druid(game, game.Bob);
        await Enchant(game, "Prison Term", druid);
        game.Script(game.Alice).QueueYesNo(accepts);
        var entrant = (Permanent)game.Enter(game.Players[^1], next);
        await game.ResolveAsync();

        // CR 303.4j: an Aura that can't enchant the new creature stays where it is.
        Assert.Equal((!moves, moves), (game.Services.Effects.HasActivationRestriction(druid),
            game.Services.Effects.HasActivationRestriction(entrant)));
    }

    private static async Task Enchant(TestGame game, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "3WWUU");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
    }

    private static async Task Detain(TestGame game, Player player, Permanent target)
    {
        game.SetTurn(player);
        var decree = game.Place(player, "Lyev Decree", ZoneType.Hand);
        game.AddMana(player, "1W");
        game.Script(player).QueueTargets([target]);
        Assert.True(await game.CastAsync(player, decree));
        await game.ResolveAsync();
    }

    [Fact]
    public async Task AFlashAuraLeavesAnActivationOnTheStackAndTheCreatureCanCrewAnotherPermanent()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Bob);
        var druid = PermanentBanGame.Druid(game, game.Bob);
        druid.Tap();
        var untap = Assert.Single(druid.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility);
        Assert.True(await game.ActivateAsync(game.Bob, untap));

        var aura = game.Place(game.Alice, "Lawmage's Binding", ZoneType.Hand);
        game.AddMana(game.Alice, "1WU");
        Assert.True(await game.CastAsync(game.Alice, aura, druid));
        await game.ResolveAsync();
        Assert.False(druid.IsTapped);
        Assert.False(await game.ActivateAsync(game.Bob, untap));

        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(druid, 2, 2));
        var copter = game.Place(game.Bob, "Smuggler's Copter");
        var crew = Assert.Single(copter.Abilities.OfType<ActivatedAbility>());
        var tapOthers = Assert.Single(crew.Costs.OfType<ITapChoiceCost>());
        Assert.Contains(druid, tapOthers.EligibleToTap(game.Bob));
        Assert.True(await game.ActivateAsync(game.Bob, crew));
        Assert.True(druid.IsTapped);
    }

    [Theory]
    [InlineData(false, "Arrest", "2W", 2)]
    [InlineData(true, "Arrest", "2W", 2)]
    [InlineData(false, "Lyev Decree", "1W", 2)]
    [InlineData(true, "Lyev Decree", "1W", 2)]
    [InlineData(false, "Arrest", "2W", 4)]
    [InlineData(true, "Arrest", "2W", 4)]
    [InlineData(false, "Lyev Decree", "1W", 4)]
    [InlineData(true, "Lyev Decree", "1W", 4)]
    public async Task BothBotsTargetTheUsefulEnemyPermanent(bool client, string name, string cost, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var locked = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var ordinary = (Permanent)game.Place(seats == 4 ? game.Carol : game.Bob, "Memnite");
        var druid = PermanentBanGame.Druid(game, game.Players[^1]);
        var ourDruid = PermanentBanGame.Druid(game, game.Alice);
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, locked));
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotBlock, locked));
        effects.Register(RuleEffects.CantActivate(locked, excludesManaAbilities: false));

        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, cost);
        game.SetAgent(game.Alice, client
            ? BotSeat.Create(game.Alice, "Default", seed: 361, strategy: "heuristic")
            : new HeuristicBotAgent());
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.True(effects.HasActivationRestriction(druid));
        Assert.Equal(name == "Lyev Decree", effects.HasActivationRestriction(ordinary));
        Assert.False(effects.HasActivationRestriction(ourDruid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotDoesNotProposeAnActivationThatABanStops(bool locked)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        var copter = (Permanent)game.Place(game.Bob, "Smuggler's Copter");
        ((Permanent)game.Place(game.Bob, "Hill Giant")).ClearSummoningSickness();
        copter.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        if (locked) await Enchant(game, "Faith's Fetters", copter);

        game.SetTurn(game.Bob);
        var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Bob));
        Assert.Equal(!locked, action is PriorityAction.ActivateAbility { Ability: var crew } && ReferenceEquals(crew.Source, copter));
    }
}
