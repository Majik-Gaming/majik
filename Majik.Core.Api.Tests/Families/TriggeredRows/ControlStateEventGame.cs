using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlStateEventGame : TriggerEventGame
{
    private const string NoIslands = "When you control no Islands";
    private const string NoOthers = "When you control no other creatures";
    internal const string Dwarf = "When you control a Dwarf";
    internal const string SmallCreature = "When you control a creature with toughness 2 or less";

    internal override string Id => "control-state";
    internal override IReadOnlyList<string> Heads => [NoIslands, NoOthers, Dwarf, SmallCreature,
        "When you control no Swamps", "When you control no Forests", "When you control no artifacts", "When you control no lands",
        "When you control no other artifacts", "When you control no enchantments", "When you control no snow lands"];
    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is SacrificeSourceInstructionGame ? null
            : "CR 603.8: the proved instruction removes the source so it cannot trigger again.";

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var enables = head switch
        {
            NoIslands => game.Place(you, "Island"),
            NoOthers => Creature(game, you),
            "When you control no Swamps" => game.Place(you, "Swamp"),
            "When you control no Forests" => game.Place(you, "Forest"),
            "When you control no artifacts" or "When you control no other artifacts" => game.Place(you, "Sol Ring"),
            "When you control no enchantments" => game.Place(you, "Glorious Anthem"),
            "When you control no lands" => game.Place(you, "Wastes"),
            "When you control no snow lands" => game.Place(you, "Snow-Covered Island"),
            _ => MatchingCreature(game, game.Players.First(seat => seat != you), head),
        };
        if (head == SmallCreature)
        {
            var witness = CardDefinition.Creature("Fixture Toughness Three", "", 1, 3);
            game.Place(you, (Card)DefinitionBuild.Build(witness.Build(), you));
        }
        await game.EnterAsync(you, source);
        Assert.DoesNotContain(game.Services.Triggers.QueuedSince(0), firing => firing.Source == source);
        if (head is Dwarf or SmallCreature) enables.ChangeController(you);
        else ScenarioKit.Leave(game, enables);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    internal static Card MatchingCreature(TestGame game, Player player, string head) =>
        (Card)game.Place(player, head == Dwarf ? "Universal Automaton" : "Ornithopter");

    // CR 603.8. A game proving another line can supply what keeps a mandatory state trigger from firing.
    internal static void SustainForOtherLines(TestGame game, string name, params Player[] seats)
    {
        var definition = NamedCardFactory.DeclaredDefinitionOf(name);
        if (definition is null) return;
        var table = Table.Of(game);
        foreach (var trigger in definition.Faces[0].Abilities.OfType<TriggeredAbilityDef>())
        {
            if (trigger.When is not TriggerDef.ControlState { Condition: ConditionDef.YouControlNone none }
                || trigger.Effect is not EffectDef.SacrificeSource) continue;
            var support = none.Filter switch
            {
                ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Island } => "Island",
                ObjectFilter.HasCardType { Type: CardType.Artifact } => "Darksteel Relic",
                ObjectFilter.HasCardType { Type: CardType.Enchantment } => "Glorious Anthem",
                _ => null,
            };
            if (support is null) continue;
            foreach (var player in (seats.Length == 0 ? new[] { table.Owner, table.You } : seats).Distinct())
            {
                var helper = (Permanent)game.Place(player, support);
                // A fixture land may keep the source in play without paying for the line under test.
                if (helper.CardTypes.Contains(CardType.Land)) helper.Tap();
            }
        }
    }
}
