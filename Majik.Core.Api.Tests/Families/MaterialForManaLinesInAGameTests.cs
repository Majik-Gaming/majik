using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(MaterialForManaFamily.FamilyName)]
public sealed class MaterialForManaLinesInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(MaterialForManaFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);
    public static TheoryData<string> Cards() => Family.Cards();

    [SecondEffectCase]
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachOutputPaysThePrintedCost(string name) => Play(name);

    private static async Task Play(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        foreach (var line in Family.LinesOf(name))
        {
            var activation = Assert.IsType<FixedManaActivation>(FixedManaActivation.Read(line.Text, card));
            var material = Assert.IsAssignableFrom<CostDef>(activation.MaterialCost);
            foreach (var seats in new[] { 2, 4 })
            foreach (var chosen in FixedManaOutputRow.Options(activation.Output))
            {
                using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
                var source = (Permanent)game.Place(game.Alice, name);
                if (activation.Tap) source.ClearSummoningSickness();
                var abilities = source.EffectiveAbilities.OfType<ManaAbility>()
                    .Where(ability => ability.HasAdditionalCost && ability.TapsAsCost == activation.Tap
                        && ability.CostSacrificesOrDiscards == (material is CostDef.Sacrifice)).ToArray();
                Assert.Equal(FixedManaOutputRow.Options(activation.Output).Select(ManaCost.Parse),
                    abilities.Select(ability => ability.ManaGenerated));
                var mana = ManaCost.Parse(chosen);
                var ability = Assert.Single(abilities, ability => ability.ManaGenerated == mana);
                var action = new PriorityAction.ActivateManaAbility(source, ability);

                var opponentFodder = Arrange(game, game.Bob, material, first: 100);
                if (material is CostDef.TapPermanents tap
                    && (activation.Tap || tap.ExcludeSource || tap.Count > 1 || !TapNouns.Names(tap.Noun, source)))
                {
                    Assert.False(await game.ActAsync(game.Alice, action));
                    Assert.True(game.Alice.ManaPool.IsEmpty);
                }
                var picks = Arrange(game, game.Bob, material);
                var keeper = game.Place(game.Alice, "Mountain");
                foreach (var pick in picks)
                {
                    game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(pick, game.Alice, keeper));
                    Assert.Same(game.Alice, pick.Controller);
                }
                foreach (var cardToPay in picks)
                    if (material is CostDef.TapPermanents) Assert.False(cardToPay.IsTapped);
                game.Script(game.Alice).QueueChoice(candidates =>
                {
                    Assert.All(opponentFodder, permanent => Assert.DoesNotContain(permanent, candidates));
                    return picks;
                });

                Assert.True(await game.ActAsync(game.Alice, action));
                Assert.Equal(ManaCounts.Of(mana, source.Supertypes.Contains(CardSupertype.Snow)), game.Alice.ManaPool.Counts);
                Assert.Equal(activation.Tap, source.IsTapped);
                Assert.True(source.IsPresentOnBattlefield);
                foreach (var pick in picks)
                    if (material is CostDef.Sacrifice)
                    {
                        Assert.False(pick.IsPresentOnBattlefield);
                        if (!pick.IsToken) Assert.Contains(pick, game.Bob.Zones.Graveyard.GetCards());
                    }
                    else Assert.True(pick.IsTapped);
                Assert.All(opponentFodder, permanent => Assert.True(permanent.IsPresentOnBattlefield));
                Assert.Empty(game.Services.Stack.GetAll());
            }
        }
    }

    internal static Permanent[] Arrange(TestGame game, Player player, CostDef material, int first = 0)
    {
        var (noun, amount) = material switch
        {
            CostDef.Sacrifice sacrifice => (sacrifice.Noun[(sacrifice.Noun.IndexOf(' ') + 1)..], sacrifice.Count),
            CostDef.TapPermanents tap => (tap.Noun, tap.Count),
            _ => throw new ArgumentException("Expected a material mana cost.", nameof(material)),
        };
        if (noun.StartsWith("other ", StringComparison.Ordinal)) noun = noun["other ".Length..];
        var tapped = noun.StartsWith("tapped ", StringComparison.Ordinal);
        if (tapped) noun = noun["tapped ".Length..];
        if (noun.StartsWith("untapped ", StringComparison.Ordinal)) noun = noun["untapped ".Length..];
        return Enumerable.Range(first, amount).Select(index =>
        {
            var permanent = TapNouns.Fodder(game, player, noun, index, startingToken: true);
            if (tapped) permanent.Tap();
            return permanent;
        }).ToArray();
    }
}
