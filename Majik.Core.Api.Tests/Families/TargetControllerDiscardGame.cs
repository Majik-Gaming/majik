using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Target ownership, legal targets and independent riders (CR 108.3, 608.2b, 608.2c, 608.2h).</summary>
internal static class TargetControllerDiscardGame
{
    internal static bool Reads(CardEntity card) => card.OracleText!.Contains(" discards ", StringComparison.Ordinal);

    internal static Task Play(string name, Variant variant, bool invalid = false, bool pay = false, bool replace = false,
        bool indestructible = false)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        return Play(row.OracleText!, variant, (game, caster, targets) =>
            ScenarioKit.Cast(game, caster, name, SpellLines.Mana(row.ManaCost), targets),
            invalid, pay, replace, indestructible);
    }

    internal static async Task Play(string printed, Variant variant, Func<TestGame, Player, object[], Task<Card>> cast,
        bool invalid = false, bool pay = false, bool replace = false, bool indestructible = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var you = game.Alice;
        var foe = game.Players.Last();
        var counter = printed.StartsWith("counter ", StringComparison.OrdinalIgnoreCase);
        var bounce = printed.StartsWith("return ", StringComparison.OrdinalIgnoreCase);
        var count = Regex.Match(printed, @"discards (a|two|three) cards?").Groups[1].Value switch
        {
            "a" => 1, "two" => 2, "three" => 3,
            _ => throw new ArgumentException(printed, nameof(printed)),
        };
        foreach (var player in game.Players)
            for (var i = 0; i < count + 1; i++)
                game.Place(player, "Forest", ZoneType.Hand);

        var discards = game.Record<DiscardedEvent>();
        if (replace) await ScenarioKit.PutReplacement(game, foe, ScenarioKit.GraveyardReplacement);
        game.SetTurn(counter ? foe : you);
        var affected = foe;
        Card first;
        object target;
        if (counter)
        {
            if (pay) game.Place(foe, "Forest");
            first = await ScenarioKit.Cast(game, foe, "Grizzly Bears", "1G");
            target = game.Services.Stack.GetAll().Single();
            if (printed.Contains("unless", StringComparison.Ordinal))
                game.Script(foe).QueueYesNo(pay);
        }
        else
        {
            var example = printed.Contains("target land", StringComparison.Ordinal) ? "Forest"
                : indestructible ? "Darksteel Myr" : "Grizzly Bears";
            first = variant == Variant.ControlChange ? ScenarioKit.Steal(game, foe, you, example) : game.Place(foe, example);
            if (!bounce && variant == Variant.ControlChange) affected = you;
            if (bounce && count == 1)
                game.Script(affected).QueueFromHand(options => options.Single(card => card.Name == first.Name));
            target = first;
        }

        var rider = await cast(game, you, [target]);
        if (variant == Variant.Copy)
        {
            var original = game.Services.Stack.GetAll().First(item => item is Majik.Core.Spells.Spell spell && spell.Card == rider);
            await ScenarioKit.Cast(game, foe, ScenarioKit.SpellCopier, "RR", original);
            game.Script(foe).QueueTargets([target]);
        }
        if (invalid && counter)
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", target);
        if (invalid && !counter)
            ScenarioKit.Leave(game, first, ZoneType.Exile);

        await game.ResolveAsync();
        Assert.Equal(invalid ? 0 : count, discards.Count);
        Assert.All(discards, discard => Assert.Same(affected, discard.Player));
        if (invalid) return;
        Assert.Equal(indestructible || pay ? ZoneType.Battlefield : replace ? ZoneType.Exile : ZoneType.Graveyard,
            first.Zone);
        if (bounce && count == 1) Assert.Equal(first.Name, Assert.Single(discards).Card.Name);
    }
}
