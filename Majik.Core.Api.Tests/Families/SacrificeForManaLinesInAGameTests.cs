using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(SacrificeForManaFamily.FamilyName)]
public sealed class SacrificeForManaLinesInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(SacrificeForManaFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EachPrintedSacrificeManaAbilityPaysImmediately(string name) => Play(name);

    // CR 605.1a, 605.3a–b: only the current controller may use this mana ability,
    // including while paying for a spell. The sacrifice has neither a tap cost nor a stack entry.
    private static async Task Play(string name)
    {
        var line = Assert.Single(Family.LinesOf(name));
        var mana = ManaCost.Parse(line.Text[(line.Text.IndexOf(": Add ", StringComparison.Ordinal) + ": Add ".Length)..^1]);

        using (var game = Table.New(Variant.Plain, ScenarioKit.Library))
        {
            var source = (Permanent)game.Place(game.Alice, name);
            source.Tap();
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            game.SetTurn(game.Bob);
            var ability = Assert.Single(source.EffectiveAbilities.OfType<ManaAbility>(), ability => ability.CostSacrificesOnlyItsSource);
            var action = new PriorityAction.ActivateManaAbility(source, ability);

            Assert.False(await game.ActAsync(game.Alice, action));
            Assert.True(source.IsPresentOnBattlefield);
            Assert.True(await game.ActAsync(game.Bob, action));

            Assert.Equal(ZoneType.Graveyard, source.Zone);
            Assert.Contains(source, game.Alice.Zones.Graveyard.CardsView);
            Assert.Empty(game.Services.Stack.GetAll());
            Assert.Equal(ManaCounts.Of(mana), game.Bob.ManaPool.Counts);
            Assert.All(game.Players.Where(player => player != game.Bob), player => Assert.True(player.ManaPool.IsEmpty));
        }

        using (var game = Table.New(Variant.Plain, ScenarioKit.Library))
        {
            var you = game.Alice;
            var source = (Permanent)game.Place(you, name);
            source.Tap();
            var fixture = CardDefinition.Artifact("Sacrifice mana payment fixture", $"{{{mana.TotalValue}}}").Build();
            var spell = game.Place(you, DefinitionBuild.Build(fixture, you), ZoneType.Hand);
            game.Script(you).QueueMana(request => request.AnswerFrom([source]));

            Assert.True(await game.CastAsync(you, spell));
            Assert.Equal(ZoneType.Graveyard, source.Zone);
            Assert.True(you.ManaPool.IsEmpty);
            Assert.Single(game.Services.Stack.GetAll());
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, spell.Zone);
        }
    }
}
