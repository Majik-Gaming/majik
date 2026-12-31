using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the enchant line of an unrestricted creature Aura or one whose host must be
/// an opponent's creature (CR 303.4a, 702.5a, 704.5m).
/// Its other lines have their own games in the whole-card proof.</summary>
internal static class CreatureAuraEnchantGame
{
    private static readonly EnchantCreatureFamily Family = new();

    internal static bool Selects(CardEntity card)
    {
        if (!HasOrdinaryDefinition(card) && Side(card) is null) return false;
        CardRecords.All.TryGetValue(card.Name, out var record);
        return PrintedLines.Of(card).Where(line => line.Number > 0).All(line =>
            line.Text is "Enchant creature" or "Enchant creature an opponent controls" or "Enchant creature you control"
            || record?.Lines.Any(proof => proof.Line == line.Number && proof.IsProved) == true
            || FamilyRegistry.LineFamilies.Any(family => family.Name != EnchantCreatureFamily.FamilyName
                && family.WouldClaim(card, line) && !family.NotYet().ContainsKey(card.Name)));
    }

    internal static bool HasOrdinaryDefinition(CardEntity card) =>
        card.TypeLine.Contains("Aura", StringComparison.Ordinal) && PrintedLines.Of(card).Any(line => Family.Read(card, line) is { Parameters: "creature" })
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face]
        && face.Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>().Take(2).ToArray()
            is [{ Allowed: EnchantCreatureFamily.Host.Creature }];

    private static string? Side(CardEntity card) =>
        card.TypeLine.Contains("Aura", StringComparison.Ordinal)
        && PrintedLines.Of(card).Select(line => line.Text).FirstOrDefault(
            text => text is "Enchant creature you control" or "Enchant creature an opponent controls") is { } restriction
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face]
        && face.Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>().Take(2).ToArray()
            is [{ Allowed: EnchantCreatureFamily.Host.CreatureYouControl or EnchantCreatureFamily.Host.CreatureAnOpponentControls }]
            ? restriction["Enchant ".Length..] : null;

    // CR 303.4f, 704.5m: a game of an Aura's later ability starts with its attachment in place.
    internal static Permanent PlaceSource(TestGame game, Table table, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var enchantsOwnCreature = Side(row) == "creature you control";
        if (!HasOrdinaryDefinition(row) && !enchantsOwnCreature) return table.Put(name);
        var host = (Permanent)game.Place(table.You, StaticBonusLinesInAGameTests.Host);
        if (enchantsOwnCreature && table.Variant == Variant.ControlChange)
        {
            var firstHost = (Permanent)game.Place(table.Owner, StaticBonusLinesInAGameTests.Host);
            var aura = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, table.Owner,
                auraEntry: AuraEntry.AttachedTo(firstHost));
            aura.ChangeController(table.You);
            aura.AttachTo(host);
            Assert.Same(host, aura.AttachedTo);
            return aura;
        }
        return AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, name, host, textRoute: false);
    }

    internal static async Task Play(CardEntity card, int seats = 2)
    {
        using var game = new TestGame(alice: new(Deck: [card.Name, .. ScenarioKit.Library]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        Table.Count();
        var aura = (Permanent)game.Alice.Zones.Library.GetCards().First();
        Assert.True(CardImplementation.IsPlayable(aura, out var refusal), refusal);
        var side = Side(card);
        var words = side is null ? EnchantCreatureFamily.Keyword : "Enchant " + side;
        Assert.Single(aura.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == words);
        game.Services.Zones.MoveCard(aura, ZoneType.Library, ZoneType.Hand);
        var creatures = game.Players.Select(seat => (Permanent)game.Place(seat, StaticBonusLinesInAGameTests.Host)).ToArray();
        var legalHosts = side switch
        {
            "creature you control" => [creatures[0]],
            "creature an opponent controls" => creatures[1..],
            _ => creatures,
        };
        var host = legalHosts[^1];
        game.Place(game.Bob, "Forest");
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(card.ManaCost));
        if (PrintedLines.Of(card).Any(line => line.Text == "Flash"))
            game.SetTurn(game.Bob, StepStateType.Upkeep);

        Permanent? attachedOnEntry = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == aura && move.ToZone == ZoneType.Battlefield)
                attachedOnEntry = aura.AttachedTo as Permanent;
        });

        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, host));
        Assert.Equal(legalHosts.Length, offered.Count);
        Assert.All(legalHosts, creature => Assert.Contains(creature, offered));
        Assert.Null(aura.AttachedTo);

        // Resolve the spell itself before waiting triggers go on the stack. Their games play those lines.
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        Assert.Same(host, attachedOnEntry);
        Assert.Same(host, aura.AttachedTo);

        if (side is not null) host.ChangeController(host.Controller == game.Alice ? game.Bob : game.Alice);
        else ScenarioKit.Leave(game, host, ZoneType.Exile);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(aura.AttachedTo);
    }
}
