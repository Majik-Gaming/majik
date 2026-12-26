using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Combat;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058: every card the conditions made playable, at its event with its condition false and true, at 2
/// and 4 seats. What the ability then does is the whole-card games'.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each card at its event with its condition false and true: nothing triggers, or one ability")]
public sealed class TriggerConditionsOnCardsInAGameTests
{
    public enum When { Enters, Attacks, Damage, Upkeep, End, Combat }

    public static TheoryData<string, When, string> Cards => new()
    {
        { "Adherent of Hope", When.Combat, "you control a Basri planeswalker" },
        { "Ajani's Comrade", When.Combat, "you control an Ajani planeswalker" },
        { "Apothecary Geist", When.Enters, "you control another Spirit" },
        { "Ash, Party Crasher", When.Attacks, "two or more nonland permanents entered the battlefield under your control this turn" },
        { "Belligerent of the Ball", When.Combat, "two or more nonland permanents entered the battlefield under your control this turn" },
        { "Blade-Tribe Berserkers", When.Enters, "you control three or more artifacts" },
        { "Donatello, Turtle Techie", When.Enters, "you control an artifact" },
        { "Dreamcaller Siren", When.Enters, "you control another Pirate" },
        { "Drumhunter", When.End, "you control a creature with power 5 or greater" },
        { "Dundoolin Weaver", When.Enters, "you control three or more creatures" },
        { "Exuberant Firestoker", When.End, "you control a creature with power 5 or greater" },
        { "Ghitu Journeymage", When.Enters, "you control another Wizard" },
        { "Heir of the Wilds", When.Attacks, "you control a creature with power 4 or greater" },
        { "Historian of Zhalfir", When.Attacks, "you control a Teferi planeswalker" },
        { "Karplusan Hound", When.Attacks, "you control a Chandra planeswalker" },
        { "Lady of Laughter", When.End, "two or more nonland permanents entered the battlefield under your control this turn" },
        { "Lagonna-Band Elder", When.Enters, "you control an enchantment" },
        { "Lumengrid Drake", When.Enters, "you control three or more artifacts" },
        { "Mirror-Sigil Sergeant", When.Upkeep, "you control a blue permanent" },
        { "Moonlit Scavengers", When.Enters, "you control an artifact or enchantment" },
        { "Nessian Hornbeetle", When.Combat, "you control another creature with power 4 or greater" },
        { "Noggle Hedge-Mage", When.Enters, "you control two or more Islands" },
        { "Opal Lake Gatekeepers", When.Enters, "you control two or more Gates" },
        { "Ornery Dilophosaur", When.Attacks, "you control a creature with power 4 or greater" },
        { "Padeem, Consul of Innovation", When.Upkeep, "you control the artifact with the greatest mana value or tied for the greatest mana value" },
        { "Pests of Honor", When.Combat, "two or more nonland permanents entered the battlefield under your control this turn" },
        { "Resistance Squad", When.Enters, "you control another Human" },
        { "Rhox Meditant", When.Enters, "you control a green permanent" },
        { "Sabertooth Outrider", When.Attacks, "creatures you control have total power 8 or greater" },
        { "Sanctuary Raptor", When.Attacks, "you control three or more tokens" },
        { "Saruli Gatekeepers", When.Enters, "you control two or more Gates" },
        { "Scholar of Stars", When.Enters, "you control an artifact" },
        { "Scute Mob", When.Upkeep, "you control five or more lands" },
        { "Sedraxis Alchemist", When.Enters, "you control a blue permanent" },
        { "Settlement Blacksmith", When.Enters, "you control an Equipment" },
        { "Shoreline Salvager", When.Damage, "you control an Island" },
        { "Stampeding Elk Herd", When.Attacks, "creatures you control have total power 8 or greater" },
        { "Tilonalli's Knight", When.Attacks, "you control a Dinosaur" },
        { "Turret Ogre", When.Enters, "you control another creature with power 4 or greater" },
        { "Ubul Sar Gatekeepers", When.Enters, "you control two or more Gates" },
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheAbilityTriggersOnlyWhileItsConditionHolds(string name, When when, string condition)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var met in new[] { false, true })
            Assert.Equal(met ? 1 : 0, await OnTheStack(seats, name, when, condition, met));
    }

    // The abilities on the stack the first time anyone has priority after the card's event.
    private static async Task<int> OnTheStack(int seats, string name, When when, string condition, bool met)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        using var game = seats == 2
            ? new TestGame(alice: Seat(), bob: Seat())
            : new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
        var you = game.Alice;
        // Something for each target to name: an opponent's creature, and a card in your graveyard.
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(you, "Grizzly Bears", Majik.Core.Zones.ZoneType.Graveyard);
        var source = when == When.Enters ? null : (Permanent)game.Place(you, name);
        source?.ClearSummoningSickness();
        var step = when switch
        {
            When.Upkeep => StepStateType.Upkeep,
            When.End => StepStateType.End,
            When.Combat => StepStateType.BeginningOfCombat,
            When.Attacks => StepStateType.DeclareAttackers,
            When.Damage => StepStateType.CombatDamage,
            _ => StepStateType.PreCombatMain,
        };
        game.SetTurn(you);
        int? seen = null;
        PriorityAction Look(object? _)
        {
            seen ??= game.Services.Stack.GetAll().Count(on => on is not Majik.Core.Spells.Spell);
            return PriorityAction.Pass;
        }

        // The creatures the arrangements count on are the line games' board.
        if (met) TriggeredLineGames.Board.Fill(game, you);
        if (met) TriggeredIfWitness.Arrange(game, you, TriggeredWords.Of("At the beginning of your end step, you gain 1 life.")
            with { If = condition, Trigger = when == When.Attacks ? "Whenever ~ attacks" : "" });
        game.Script(you).QueuePriorityAt(step, priority => Look(priority));
        // Nothing else on either board asks its player anything, so a question means the ability was put on the stack or
        // is resolving (CR 603.3d, 603.5).
        try
        {
            switch (when)
            {
                case When.Enters:
                    game.Enter(you, name);
                    await game.ResolveAsync();
                    break;
                case When.Attacks or When.Damage:
                    game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source!, game.Bob)]));
                    await game.RunTurnAsync(you);
                    break;
                default:
                    await game.BeginStepAsync(step);
                    break;
            }
        }
        catch (InvalidOperationException asked) when (asked.Message.StartsWith("ScriptedAgent asked for", StringComparison.Ordinal))
        {
            return 1;
        }

        Assert.NotNull(seen);
        return seen.Value;
    }
}
