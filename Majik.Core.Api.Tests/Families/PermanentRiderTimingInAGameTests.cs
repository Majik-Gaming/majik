using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When both bots use a pump or a grant bound to a tap or an untap of the same permanent
/// (<see cref="TurnChangePolicy"/>): at the moment a plain one is used, since all of it is gone at cleanup (CR 514.2).</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("When both bots cast or activate a change that ends at cleanup, which no line game plays.")]
public sealed class PermanentRiderTimingInAGameTests
{
    private static readonly string[] Lands = ["Forest", "Forest", "Island", "Plains", "Swamp", "Forest", "Swamp", "Swamp"];

    // The plain pump in the first row is what the others are held to.
    [Theory]
    [InlineData("Titanic Growth", StepStateType.DeclareBlockers)]
    [InlineData("Arachnoid Adaptation", StepStateType.DeclareBlockers)]
    [InlineData("Ornamental Courage", StepStateType.DeclareBlockers)]
    [InlineData("Shore Up", StepStateType.DeclareBlockers)]
    [InlineData("Vault Skyward", StepStateType.DeclareAttackers)]
    public async Task BothBotsKeepTheSpellForTheirCombat(string card, StepStateType moment)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = Table(4, client, "Hill Giant", card);
            var attacker = Only(game.Alice, "Hill Giant");
            var casts = new List<(StepStateType? Step, object? Target)>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
                casts.Add((game.Context().CurrentPhase, ((Majik.Core.Spells.Spell)cast.Spell).ChosenTargets[0])));
            await game.RunTurnAsync(game.Alice);
            Assert.Equal((moment, (object)attacker), Assert.Single(casts));
        }
    }

    // CR 509.1a: untapped before blocks, the creature stops the attacker. It is not spent on a fight the creature would lose.
    [Theory]
    [InlineData("Ornamental Courage", "Runeclaw Bear", true)]
    [InlineData("Alarum", "Runeclaw Bear", true)]
    [InlineData("Ornamental Courage", "Craw Wurm", false)]
    public async Task BothBotsUntapABlockerThatLivesThroughTheFight(string card, string attacks, bool used)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = Table(2, client, "Hill Giant", card);
            var blocker = Only(game.Alice, "Hill Giant");
            var attacker = Only(game.Bob, "Runeclaw Bear");
            if (attacks != attacker.Name)
            {
                game.Leave(attacker, ZoneType.Exile);
                attacker = (Permanent)game.Place(game.Bob, attacks);
                attacker.ClearSummoningSickness();
            }
            blocker.Tap();
            var steps = new List<StepStateType?>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(_ => steps.Add(game.Context().CurrentPhase));
            await game.RunTurnAsync(game.Bob, 3);
            Assert.Equal(used ? [StepStateType.DeclareAttackers] : [], steps);
            Assert.Equal(used ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
            Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        }
    }

    // A card in hand or a permanent is worth more than what ends at cleanup, and mana is not spent before the turn's spells.
    [Theory]
    [InlineData("Drudge Sentinel")]
    [InlineData("Seasoned Hallowblade")]
    [InlineData("Syndicate Trafficker")]
    [InlineData("Vito's Inquisitor")]
    [InlineData("Undercity Necrolisk")]
    [InlineData("Bearer of Memory")]
    public async Task NeitherBotPaysForAChangeBeforeItMatters(string card)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = Table(4, client, card, "Craw Wurm");
            game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
            var fodder = game.Place(game.Alice, "Ornithopter");
            var activations = new List<StepStateType?>();
            game.Services.EventBus.Subscribe<AbilityActivatedEvent>(used =>
            {
                if (used.Ability is not IManaAbility) activations.Add(game.Context().CurrentPhase);
            });
            var casts = game.Record<SpellCastEvent>();
            await game.RunTurnAsync(game.Alice);
            Assert.DoesNotContain(activations, step => step is StepStateType.Upkeep or StepStateType.Draw or StepStateType.PreCombatMain);
            Assert.Single(casts);
            Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        }
    }

    [Theory]
    [InlineData("Target creature gets +2/+2 and gains reach until end of turn. Untap it.", 2, 2, false)]
    [InlineData("Untap target creature. It gets +1/+3 until end of turn.", 1, 3, false)]
    [InlineData("Put a +1/+1 counter on target creature and untap it.", null, null, null)]
    [InlineData("Target creature gets +2/+2 until end of turn. Put a flying counter on it.", null, null, null)]
    [InlineData("Draw a card. You gain 2 life.", null, null, null)]
    public void OnlyAWhollyTemporaryInstructionIsOneTurnChange(string words, int? power, int? toughness, bool? tapped)
    {
        var face = new CardEntity { Name = "Fixture", TypeLine = "Instant", ManaCost = "{0}", OracleText = words };
        var family = new OrderedStepsSpellFamily();
        var effect = family.DefineSpell(Assert.IsType<LineReading>(family.Read(face, words)))!.Effect;
        var change = OrderedSteps.TurnChangeOf(effect);
        Assert.Equal((power, toughness, tapped), (change?.Power, change?.Toughness, change?.LeavesTapped));
    }

    private static Permanent Only(Player player, string name) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Single(permanent => permanent.Name == name);

    private static TestGame Table(int seats, bool client, string creature, string inHand)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 12)]);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        foreach (var land in Lands) game.Place(game.Alice, land);
        game.Place(game.Alice, creature);
        game.Place(game.Bob, "Runeclaw Bear");
        foreach (var permanent in game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Permanent>())
            permanent.ClearSummoningSickness();
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
        game.Place(game.Alice, inHand, ZoneType.Hand);
        return game;
    }
}
