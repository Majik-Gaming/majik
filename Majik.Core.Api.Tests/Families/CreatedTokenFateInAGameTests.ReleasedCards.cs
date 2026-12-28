using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    private const string Dronesmith = "Harried Dronesmith";
    private const string Visionary = "L'Rell, Fierce Visionary";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Dronesmith, 1)]
    public async Task DronesmithGrantsHasteThenWaitsForItsControllersEndStep(int seats)
    {
        using var game = TableWithDeck(seats);
        game.Place(game.Alice, Dronesmith);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var thopter = Assert.Single(Tokens(game));
        Assert.Equal((1, 1), thopter.PrintedPowerToughness);
        Assert.Equal(CardSubtype.Thopter, Assert.Single(thopter.GetEffectiveSubtypes()));
        Assert.Contains(CardType.Artifact, thopter.CardTypes);
        Assert.Empty(thopter.GetEffectiveColors());
        Assert.True(thopter.HasEffectiveKeyword("Flying"));
        Assert.True(CombatAbilities.HasHaste(thopter));
        Assert.DoesNotContain("Haste", thopter.TokenDefinition?.Keywords ?? []);
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(thopter, Assert.Single(Tokens(game)));
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Contains(moves, move => move.Card == thopter && move.ToZone == ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Visionary, 1)]
    [Validates(Visionary, 2)]
    public async Task VisionaryCanSpendTheWarriorBeforeItWouldBeSacrificed(int seats)
    {
        using var game = TableWithDeck(seats);
        game.SetTurn(game.Alice);
        var visionary = (Permanent)game.Place(game.Alice, Visionary);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var warrior = Assert.Single(Tokens(game));
        Assert.Equal((2, 1), warrior.PrintedPowerToughness);
        Assert.Equal([CardSubtype.Klingon, CardSubtype.Warrior], warrior.GetEffectiveSubtypes());
        Assert.Equal([ManaColor.Red], warrior.GetEffectiveColors());
        Assert.True(CombatAbilities.HasHaste(warrior));

        var other = (Permanent)game.Place(game.Alice, "Memnite");
        Assert.Same(warrior, SacrificeTradePolicy.LeastValuableFirst([other, warrior])[0]);
        var top = game.Alice.Zones.Library.CardsView.First();
        game.Script(game.Alice).QueueChoice(_ => [warrior]);
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([top], []));
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(visionary.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Contains(top, game.Alice.Zones.Graveyard.CardsView);
        Assert.False(warrior.IsPresentOnBattlefield);
        Assert.True(other.IsPresentOnBattlefield);

        // A fresh batch left alone is sacrificed at the ordinary end step.
        game.SetTurn(game.Alice, turn: 2);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var soldier = Assert.Single(Tokens(game));
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Contains(moves, move => move.Card == soldier && move.ToZone == ZoneType.Graveyard);
    }

    [ReleaseCardTheory]
    [Trait("Category", "DeckCardBehaviour")]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Thatcher Revolt", 2, "2R", "Human Token", 3, 1, 1, "Haste")]
    [InlineData("Thatcher Revolt", 4, "2R", "Human Token", 3, 1, 1, "Haste")]
    [InlineData("Tidal Wave", 2, "2U", "Wall Token", 1, 5, 5, "Defender")]
    [InlineData("Tidal Wave", 4, "2U", "Wall Token", 1, 5, 5, "Defender")]
    [InlineData("Hungry for More", 2, "BR", "Vampire Token", 1, 3, 1, "Lifelink")]
    [InlineData("Hungry for More", 4, "BR", "Vampire Token", 1, 3, 1, "Lifelink")]
    public async Task BothSeatCountsCastAndSacrificeThePrintedSpellBatch(
        string name, int seats, string mana, string tokenName, int count, int power, int toughness, string keyword)
    {
        using var game = TableWithDeck(seats);
        game.SetTurn(game.Alice);
        var cast = await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        await CheckBatch();
        if (name != "Hungry for More") return;
        const string flashback = "1BR";
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, flashback);
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(cast, [], AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(flashback)))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, cast.Zone);
        await CheckBatch();

        async Task CheckBatch()
        {
            var entrants = Tokens(game);
            Assert.Equal(count, entrants.Length);
            Assert.All(entrants, token =>
            {
                Assert.Equal(tokenName, token.Name);
                Assert.Equal((power, toughness), token.PrintedPowerToughness);
                Assert.True(token.HasEffectiveKeyword(keyword));
                if (name != "Hungry for More") return;
                Assert.True(token.HasEffectiveKeyword("Haste"));
                Assert.True(token.HasEffectiveKeyword("Trample"));
                Assert.Equal([ManaColor.Black, ManaColor.Red], token.GetEffectiveColors());
            });
            var moves = game.Record<CardMovedEvent>();
            await game.BeginStepAsync(StepStateType.End);
            Assert.Empty(Tokens(game));
            Assert.Equal(count, moves.Count(move => move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard,
                Card: Permanent token } && entrants.Contains(token)));
        }
    }
}
