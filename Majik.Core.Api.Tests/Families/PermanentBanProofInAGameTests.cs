using System.Text.Json;
using Majik.Bot;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Rules;
using Majik.Core.Abilities;
using Majik.Core.Cards;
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
        var shared = new ActivatedAbility(target, game.Bob) { AnyPlayerMayActivate = true };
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
        Assert.True(await game.ActivateAsync(game.Carol, shared));
        await game.ResolveAsync();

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
}
