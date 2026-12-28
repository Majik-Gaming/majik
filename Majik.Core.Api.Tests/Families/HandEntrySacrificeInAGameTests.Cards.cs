using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The complete cards at two and four seats, including attacks, a loyalty activation and the Elemental bonus.")]
public sealed partial class HandEntrySacrificeInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Arms Race", "Myr Enforcer", "3R", 4)]
    [InlineData("Incandescent Soulstoke", "Mulldrifter", "1R", 3)]
    [InlineData("Meek Attack", "Thalia, Heretic Cathar", "1R", 3)]
    [InlineData("Planebound Accomplice", "Chandra, Torch of Defiance", "R", 0)]
    [InlineData("Sneak Attack", "Hill Giant", "R", 3)]
    public async Task EachCardPlaysWholeAtTwoAndFourSeats(string name, string card, string cost, int damage)
    {
        var catalog = EmbeddedCardRepository.Shared;
        foreach (var seats in new[] { 2, 4 })
        {
            Assert.Empty(CardPlayability.RefusedIn([name], catalog, seats: seats));
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            game.SetTurn(you);
            var source = (Permanent)game.Place(you, name, ZoneType.Hand);
            var entrant = (Permanent)game.Place(you, card, ZoneType.Hand);
            var sacrifices = game.Record<PermanentSacrificedEvent>();
            game.AddMana(you, catalog.GetByName(name)!.ManaCost!);
            Assert.True(await game.CastAsync(you, source));
            await game.ResolveAsync();
            source.ClearSummoningSickness();
            game.AddMana(you, cost);
            if (name == "Meek Attack") game.Place(you, "Hill Giant", ZoneType.Hand);
            game.Script(you).QueueFromHand(choices => Assert.Single(choices));
            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
            await game.ResolveAsync();
            Assert.True(entrant.IsPresentOnBattlefield);

            if (damage == 0)
            {
                var loyalty = entrant.Abilities.OfType<LoyaltyAbility>().Where(ability => ability.LoyaltyChange == 1).Last();
                Assert.True(await game.ActAsync(you, new PriorityAction.ActivateLoyaltyAbility(loyalty, [])));
                await game.ResolveAsync();
                Assert.True(entrant.LoyaltyAbilityActivatedThisTurn);
                await game.BeginStepAsync(StepStateType.End);
            }
            else
            {
                Assert.Equal(damage, entrant.GetEffectivePower());
                Assert.True(entrant.HasEffectiveKeyword("Haste"));
                var attacks = game.Record<CreatureAttacksEvent>();
                game.Script(you).QueueAttackers(new CombatPlan([new(entrant, game.Bob)]));
                await game.RunTurnAsync(you);
                Assert.Same(entrant, Assert.Single(attacks).Attacker);
                Assert.Equal(20 - damage, game.Bob.LifeTotal);
            }

            Assert.Equal(ZoneType.Graveyard, entrant.Zone);
            Assert.Same(entrant, Assert.Single(sacrifices).SacrificedCard);
        }
    }
}
