using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>A target of a triggered ability may be bounded by its event: "that player", "that much", the spell's mana value
/// (CR 603.2, 603.3d). The bots ask before there is an event, and a forecast that has no number gets no candidate,
/// never an error.</summary>
[Trait("Category", "Guard")]
public sealed class EventBoundTargetGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryPlayableTriggersTargetIsAskedWithoutAFiringAndEveryBoundByAnEventInEveryForecast()
    {
        using var game = new TestGame(playersGame: true);
        game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears");
        var context = game.Context(game.Alice);
        var bounded = new SortedDictionary<string, List<TriggeredAbilityDef>>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue))
        {
            if (row.IsAnotherPrinting || NamedCardFactory.DefinitionOf(row.Name) is not { } definition) continue;
            foreach (var frame in Nodes(definition).OfType<TriggeredAbilityDef>())
                foreach (var spec in Nodes(frame).OfType<TargetSpec>())
                {
                    if (Nodes(spec).Any(ReadsItsEvent))
                        (bounded.TryGetValue(row.Name, out var frames) ? frames : bounded[row.Name] = []).Add(frame);
                    // The forecasts' view of a trigger that has not fired: its controller and its source, no event.
                    Attempt(row.Name, () => TargetEvaluator.Candidates(spec, context, new TargetChooser(game.Alice)));
                }
        }
        foreach (var (name, frames) in bounded) Attempt(name, () => Forecast(name, frames));

        output.WriteLine($"{bounded.Count} playable cards have a target bounded by their event: {string.Join("; ", bounded.Keys)}");
        Assert.Contains("Venerable Warsinger", bounded.Keys);
        Assert.Contains("Hammerhead Tyrant", bounded.Keys);
        Assert.Empty(failures);

        void Attempt(string name, Action ask)
        {
            try { ask(); }
            catch (Exception error) { failures.Add($"{name}: {error.GetType().Name}: {error.Message}"); }
        }
    }

    // Each way a bot weighs a trigger before it fires: the ability itself, with and without a number, whoever has it (a spell
    // grants some), and for a permanent the attack and the block with the card in play.
    private static void Forecast(string name, IReadOnlyList<TriggeredAbilityDef> frames)
    {
        using var game = new TestGame(playersGame: true);
        var you = game.Alice;
        game.Place(you, "Ornithopter", ZoneType.Graveyard);
        game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears");
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        using var scope = game.Game.EnterScope();
        foreach (var frame in frames)
        {
            CombatHitValue.Value(frame, you, you, host, game.Bob, host, damage: null);
            CombatHitValue.Value(frame, you, you, host, game.Bob, host, damage: 3);
        }
        if (game.Place(you, name) is not Permanent card) return;
        if (card.Subtypes.Contains(Cards.Types.CardSubtype.Aura) || card.Subtypes.Contains(Cards.Types.CardSubtype.Equipment))
            card.AttachTo(host);
        var attacker = card.IsEffectivelyCreature() ? card : host;

        AttackRewardPolicy.OnOpenHit(attacker, game.Bob);
        CombatHitBlockValue.For(game.Bob, attacker, Math.Max(1, attacker.CombatDamagePower()));
        GroupedHitAttackValue.For(you)?.Against(game.Bob, [attacker])?.Score([attacker]);
        GraveyardReturnPolicy.AttackOffers(attacker);
    }

    // CR 601.2c, 603.3d: "up to that many" is bounded by the number of the firing too.
    [Fact]
    public void ACeilingThatReadsTheEventIsTheFiringsNumber()
    {
        using var game = new TestGame();
        var request = new TargetRequest("target creatures", 0, int.MaxValue, [])
            { MaximumQuantity = new QuantityDef.TriggeringCombatDamage() };
        var chooser = new TargetChooser(game.Alice) { EventAmount = 2 };

        Assert.Equal(2, TargetCeilings.Bind([request], game.Context(game.Alice), chooser)!.At(0));
    }

    // Find readers independently of the offers the inventory walks. A new quantity must not silently
    // treat an absent amount as zero when used as a target bound (CR 603.3d).
    [Fact]
    public void EveryQuantityReadingTheFiringAmountDeclaresItsEvent()
    {
        var getter = typeof(ResolutionContext).GetProperty(nameof(ResolutionContext.TriggeringAmount))!.GetMethod!;
        const BindingFlags declared = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var readers = typeof(QuantityDef).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(QuantityDef))
                && type.GetMethod(nameof(QuantityDef.Evaluate), declared) is { } evaluate
                && CompiledCode.Instructions(evaluate).Any(i => (i.Op == OpCodes.Call || i.Op == OpCodes.Callvirt)
                    && i.Token == getter.MetadataToken)).ToArray();

        Assert.Contains(typeof(QuantityDef.TriggeringCombatDamage), readers);
        Assert.All(readers, type => Assert.NotNull(type.GetProperty(nameof(QuantityDef.EventAmountOffer), declared)));
    }

    private static bool ReadsItsEvent(object node) => node switch
    {
        QuantityDef quantity => quantity.EventAmountOffer != TriggerOffer.None,
        CastManaValuePermanentSelector or TriggeringPlayerPermanentSelector or DefendingPlayerPermanentSelector
            or CombatDamagedPlayerSelector => true,
        ZoneSelector { Graveyard: GraveyardTargetScope.DefendingPlayer or GraveyardTargetScope.TriggeringPlayer } => true,
        _ => false,
    };

    // Everything a definition holds, granted and reflexive abilities with their targets among them.
    private static IEnumerable<object> Nodes(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<object>();
        waiting.Push(root);
        while (waiting.TryPop(out var node))
        {
            if (!seen.Add(node)) continue;
            yield return node;
            if (node is IEnumerable many and not string && node.GetType().GetProperty("IsDefault")?.GetValue(node) is not true)
                foreach (var item in many)
                    if (item is not null) waiting.Push(item);
            for (var type = node.GetType(); type?.Namespace?.StartsWith("Majik", StringComparison.Ordinal) == true; type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                             | BindingFlags.DeclaredOnly))
                    if (!field.FieldType.IsPrimitive && field.FieldType != typeof(string) && field.GetValue(node) is { } value)
                        waiting.Push(value);
        }
    }
}
