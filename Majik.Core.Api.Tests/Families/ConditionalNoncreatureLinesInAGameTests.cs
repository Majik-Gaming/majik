using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(ConditionalNoncreatureFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class ConditionalNoncreatureLinesInAGameTests
{
    private static readonly ConditionalNoncreatureFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    internal static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string, int> Cards()
    {
        var rows = new TheoryData<string, int>();
        foreach (var name in Family.PlayedCards())
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task CrossesThePrintedThresholdInBothDirections(string name, int seats) => Play(name, seats);

    private static async Task Play(string name, int seats)
    {
        var entity = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Family.LinesOf(name).Single().Reading;
        var words = line.Parameters.Split(" is less than ", StringSplitOptions.None);
        var colors = words[0]["your devotion to ".Length..].Split(" and ")
            .Select(word => Enum.Parse<ManaColor>(word, ignoreCase: true)).ToArray();
        var threshold = words[1] == "five" ? 5 : 7;
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var god = (Permanent)game.Place(you, entity.Name, ZoneType.Hand);
        Assert.True(CurrentCharacteristics.HasType(god, CardType.Creature));
        game.Enter(you, god);
        Assert.False(god.IsEffectivelyCreature());
        Assert.True(CurrentCharacteristics.HasType(god, CardType.Enchantment));
        Assert.DoesNotContain(CardSubtype.God, god.GetEffectiveSubtypes());

        var need = threshold - Majik.Core.Game.Devotion.To(you, colors);
        var pip = ManaCost.OfType(colors[0], 1);
        var first = DefinitionBuild.Build(CardDefinition.Enchantment("Devotion fixture",
            ManaCost.OfType(colors[0], need - 1).ToBraceString()).Build(), you);
        var last = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment("Last symbol", pip.ToBraceString()).Build(), you);
        game.Enter(you, (Card)first);
        Assert.False(god.IsEffectivelyCreature());
        game.Enter(you, last);
        Assert.True(god.IsEffectivelyCreature());
        Assert.Contains(CardSubtype.God, god.GetEffectiveSubtypes());

        var removal = game.Place(game.Bob, "Disenchant", ZoneType.Hand);
        game.Place(game.Bob, "Plains");
        game.Place(game.Bob, "Plains");
        game.Script(game.Bob).QueueTargets([last]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ => new PriorityAction.CastSpell(removal, []));
        god.ClearSummoningSickness();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(god, game.Bob)]));
        script.OtherTargets = request =>
        {
            Assert.Equal(0, request.MinTargets);
            return [];
        };
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.Contains(attacks, attack => attack.Attacker == god);
        Assert.Empty(game.Script(game.Bob).ActionsReversed);
        Assert.Equal(ZoneType.Graveyard, last.Zone);
        Assert.False(god.IsEffectivelyCreature());
        Assert.Equal(20, game.Bob.LifeTotal);
    }
}
