using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>A sacrificed land for a card: the bot does not give up its last one.</summary>
public sealed class SacrificeForACardLastLandTests
{
    [Fact]
    public void TheBotKeepsItsLastLandFromMarwyn()
    {
        var s = new BotTestScenario();
        var marwyn = (Card)NamedCardFactory.Create("Marwyn, the Clearcutter", s.Self);
        marwyn.ChangeOwner(s.Self);
        s.Game.Place(s.Self, marwyn, Majik.Core.Zones.ZoneType.Battlefield);
        var swamp = (Card)NamedCardFactory.Create("Swamp", s.Self);
        swamp.ChangeOwner(s.Self);
        s.Game.Place(s.Self, swamp, Majik.Core.Zones.ZoneType.Battlefield);
        // The opponent's end step (CR 513): the only time the bot takes a card for mana.
        var context = new GameContext(s.Self, new[] { s.Self, s.Opponent }, s.Opponent, turnNumber: 3,
            currentPhase: StepStateType.End, stack: s.Stack);

        var ability = marwyn.Abilities.OfType<IActivatedAbility>().Single();

        ActivatedAbilityPolicy.ProjectActivateDelta(ability, context, s.Self, ArchetypeWeights.Prowess)
            .Should().BeNegative();
    }
}
