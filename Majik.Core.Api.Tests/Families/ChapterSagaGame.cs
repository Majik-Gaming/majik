using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of the chapter frame: a printed card made for the test, generated as a definition the way a pool card is,
/// then played. Its chapters make tokens, so what a chapter did is read off the battlefield.
/// </summary>
internal static class ChapterSagaGame
{
    internal const string Soldiers = "create a 1/1 white Soldier creature token.";
    internal const string Wolves = "create a 2/2 green Wolf creature token.";
    internal const string Dragons = "create a 4/4 red Dragon creature token with flying.";

    /// <summary>The three chapters of most games: a different token each.</summary>
    internal static readonly string Chapters = Lines(("I", Soldiers), ("II", Wolves), ("III", Dragons));

    internal static string Lines(params (string Numbers, string Effect)[] chapters) =>
        string.Join("\n", chapters.Select(c => $"{c.Numbers} — {char.ToUpperInvariant(c.Effect[0])}{c.Effect[1..]}"));

    internal static CardEntity Row(string text, string name = "Chronicle of the Test", string cost = "{1}{W}") => new()
    {
        Name = name,
        ManaCost = cost,
        TypeLine = "Enchantment — Saga",
        OracleText = text,
        Layout = "saga",
    };

    /// <summary>The generated definition of the test card: the generator refuses nothing.</summary>
    internal static CardDefinition Definition(string text, string cost = "{1}{W}")
    {
        var result = DefinitionGenerator.Generate(Row(text, cost: cost));
        result.Refusals.Should().BeEmpty();
        return result.Card!.Definition;
    }

    internal static Permanent Build(string text, Player owner, string cost = "{1}{W}") =>
        (Permanent)DefinitionBuild.Build(Definition(text, cost), owner);

    /// <summary>The card is cast from the player's hand and resolves, with what it triggers.</summary>
    internal static async Task<Permanent> Cast(TestGame game, Player player, string text)
    {
        var card = Build(text, player);
        game.Place(player, card, ZoneType.Hand);
        game.AddMana(player, "1W");
        (await game.CastAsync(player, card)).Should().BeTrue("the Saga is cast");
        await game.ResolveAsync();
        return card;
    }

    /// <summary>The card enters the battlefield; its chapters wait to be put on the stack.</summary>
    internal static async Task<Permanent> Enter(TestGame game, Player player, string text)
    {
        var card = Build(text, player);
        await game.EnterAsync(player, card);
        return card;
    }

    /// <summary>A library to draw from for the turns a game runs.</summary>
    internal static void Libraries(TestGame game)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 8; i++) game.Place(player, "Forest", ZoneType.Library);
    }

    internal static int Lore(Permanent saga) => saga.Counters.Count(CounterType.Lore);

    internal static List<Permanent> Tokens(Player player, string subtype) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken && CurrentCharacteristics.HasSubtype(p, Enum.Parse<CardSubtype>(subtype)))];

    internal static (int Soldiers, int Wolves, int Dragons) Army(Player player) =>
        (Tokens(player, "Soldier").Count, Tokens(player, "Wolf").Count, Tokens(player, "Dragon").Count);

    internal static void Change(TestGame game, Permanent saga, int lore)
    {
        using var scope = game.Game.EnterScope();
        Majik.Core.Services.CountersService.Add(saga, CounterType.Lore, lore);
    }
}
