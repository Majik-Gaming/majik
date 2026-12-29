using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class ActivationConditionControlGuardTests
{
    private const string NeedsFlyer = "Activate only if you control a creature with flying.";

    private static IEnumerable<(string Card, string Text)> GeneratedRestrictionLines()
    {
        var bespoke = BespokeScenarios().ToHashSet(StringComparer.Ordinal);
        foreach (var name in GeneratedCardInventory.Names.Order(StringComparer.Ordinal))
        {
            if (bespoke.Contains(name) || CardImplementation.RefusalOf(name) is not null) continue;
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            foreach (var line in PrintedLines.Of(card))
                if (ConditionalRestriction.IsMatch(line.Text) && (SimpleActivationProofTests.PlaysActivationRestriction(name, line.Number)
                    || NeedsOwnedFlyer(line.RecordText) || EmptyHandDamage(line.RecordText)))
                    yield return (name, line.RecordText);
        }
    }

    public static TheoryData<string, string> GeneratedConditions()
    {
        var data = new TheoryData<string, string>();
        foreach (var (card, text) in GeneratedRestrictionLines()) data.Add(card, text);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(GeneratedConditions))]
    public Task AGeneratedRestrictionUsesTheActivatingController(string card, string text) =>
        NeedsOwnedFlyer(text) ? AControlChangeUsesItsNewControllersFlier(card, text)
            : EmptyHandDamage(text) ? AControlChangeUsesItsNewControllersHand(card, text)
            : SimpleActivationProofTests.PlayStolenRestriction(card, text);

    private static bool NeedsOwnedFlyer(string text) =>
        text.EndsWith($"This creature gains flying until end of turn. {NeedsFlyer}", StringComparison.Ordinal);

    private static async Task AControlChangeUsesItsNewControllersFlier(string name, string text)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var you = game.Bob;
            var source = Steal(game, name);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a =>
                a.Definition is ActivatedAbilityDef { Timing.If: not null, Effect: EffectDef.GrantKeywords });
            game.Place(game.Alice, "Wind Drake");
            game.SetTurn(you);
            game.AddMana(you, text[..text.IndexOf(':')]);
            Assert.False(Offered(game, you, ability));
            Assert.False(await game.ActivateAsync(you, ability));
            var flier = game.Place(you, "Wind Drake");
            Assert.True(Offered(game, you, ability));
            Assert.True(await game.ActivateAsync(you, ability));
            Assert.True(you.ManaPool.IsEmpty);
            // CR 602.1b, 602.5b: once activated, the ability does not check the restriction again.
            game.Leave(flier, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.True(CombatAbilities.HasFlying(source));
        }
    }

    private static bool EmptyHandDamage(string text) =>
        text.EndsWith(" damage to any target. Activate only if you have no cards in hand.", StringComparison.Ordinal);

    private static async Task AControlChangeUsesItsNewControllersHand(string name, string text)
    {
        var printed = TargetedDamageActivationGame.Printed.Of(text);
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var you = game.Bob;
            var source = Steal(game, name);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
            game.SetTurn(you);
            game.AddMana(you, ActivationCostGame.Mana(printed.Costs));
            var otherCard = game.Place(you, "Forest", ZoneType.Hand);

            Assert.False(Offered(game, you, ability));
            Assert.False(await game.ActivateAsync(you, ability));
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(otherCard, ZoneType.Hand, ZoneType.Exile);
            game.Place(game.Alice, "Island", ZoneType.Hand);
            Assert.True(Offered(game, you, ability));
            var life = game.Alice.LifeTotal;
            Assert.True(await game.ActivateAsync(you, ability, game.Alice));
            Assert.True(source.IsTapped);
            Assert.True(you.ManaPool.IsEmpty);

            // CR 602.1b, 602.5b: putting a card in the controller's hand cannot stop the activated ability.
            game.Place(you, "Mountain", ZoneType.Hand);
            await game.ResolveAsync();
            Assert.Equal(life - printed.Amount, game.Alice.LifeTotal);
        }
    }

    private static bool Offered(TestGame game, Player you, ActivatedAbility ability) =>
        OfferedPriorityActions.For(game.Context(you), game.Services.Effects)
            .OfType<PriorityAction.ActivateAbility>().Any(action => action.Ability.Id == ability.Id);
}
