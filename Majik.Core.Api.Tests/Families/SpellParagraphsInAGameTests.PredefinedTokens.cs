using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpellParagraphsInAGameTests
{
    internal static bool ActsThenInvestigates(string first) =>
        first.StartsWith("Tap ", StringComparison.Ordinal) || first.StartsWith("Destroy target ", StringComparison.Ordinal)
        || LibraryMoveObserver.Read(first.TrimEnd('.')) is { Subject: "target permanent" };

    internal static async Task ActsThenInvestigates(string name, int seats, string first, bool choose = true, int loses = 0)
    {
        using var game = Game(seats, name);
        Table.Count();
        var you = game.Alice;
        game.SetTurn(you);
        var taps = first.StartsWith("Tap ", StringComparison.Ordinal);
        var two = first.StartsWith("Tap up to two ", StringComparison.Ordinal);
        var libraryMove = LibraryMoveObserver.Read(first.TrimEnd('.'));
        var noun = first.Contains("artifact", StringComparison.Ordinal) ? "Mind Stone" : "Craw Wurm";
        var target = libraryMove is null ? (Permanent)game.Place(game.Bob, noun)
            : (Permanent)libraryMove.Target(game, you, game.Bob, 0);
        var spell = InHand(game, name);
        var watch = libraryMove?.Watch(game, [target]);
        var second = two ? (Permanent)game.Place(game.Bob, "Grizzly Bears") : null;
        IReadOnlyList<object> picked = !choose ? [] : second is null ? [target] : [target, second];
        var actions = game.Record<KeywordActionEvent>();
        var observedFirst = false;
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action != KeywordActionFamilies.Investigate) return;
            observedFirst = !choose || (taps
                ? (loses > 0 || target.IsTapped) && (second is null || second.IsTapped)
                : target.Zone == (libraryMove is null ? ZoneType.Graveyard : ZoneType.Library));
        });

        game.Script(you).QueueTargets(picked);
        game.AddMana(you, KeywordLines.Mana(Row(name).ManaCost));
        Assert.True(await game.CastAsync(you, spell));
        Assert.Empty(actions);
        if (loses > 0) game.Leave(target, ZoneType.Exile);
        else if (libraryMove is not null) game.Services.Effects.Register(ControlEffects.Gain(target, you));
        if (loses > 1 && second is not null) game.Leave(second, ZoneType.Exile);

        await game.ResolveAsync();
        watch?.Invoke(loses == 0 && choose ? 1 : 0);
        if (loses > 0 && loses == picked.Count)
        {
            Assert.DoesNotContain(actions, action => action.Action == KeywordActionFamilies.Investigate);
            return;
        }

        Assert.True(observedFirst);
        Assert.Equal(KeywordActionFamilies.Investigate, Assert.Single(actions).Action);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
        if (choose && first.Contains("doesn't untap", StringComparison.Ordinal))
            using (game.Game.EnterScope())
                Assert.True(UntapStepRestrictions.ShouldSkipUntap(target, game.Bob));
    }

    private static bool CreatesCreatureTokens(string name, string first) => first.StartsWith("Create ", StringComparison.Ordinal)
        && new FixedCreatureTokenSpellFamily().Read(Row(name), PrintedLines.Of(Row(name)).First(line => line.Text == first)) is not null;

    // CR 608.2c: the tokens the first paragraph prints, then one investigation, for the caster alone.
    private static async Task CreatesThenInvestigates(string name, int seats, string makes)
    {
        using var game = Game(seats, name);
        Table.Count();
        var you = game.Alice;
        game.SetTurn(you);
        var printed = FixedCreatureTokenSpellInAGameTests.PrintedCohort.Read(makes);
        var actions = game.Record<KeywordActionEvent>();
        game.AddMana(you, KeywordLines.Mana(Row(name).ManaCost));

        Assert.True(await game.CastAsync(you, InHand(game, name)));
        await game.ResolveAsync();

        printed.Compare(you, you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.IsEffectivelyCreature()), printed.Count);
        Assert.Equal(KeywordActionFamilies.Investigate, Assert.Single(actions).Action);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
        Assert.All(game.Players.Where(seat => seat != you), seat =>
            Assert.DoesNotContain(seat.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true }));
    }

    private static bool Pumps(string paragraph) => PumpParagraph().IsMatch(paragraph);

    internal static Match? PumpBeforeEquippedGrant(Majik.Core.CardData.CardEntity card) =>
        Lines(card.Name).Select(line => line.Text).ToArray() is [var pump, var grant]
        && pump.StartsWith("Target creature gets ", StringComparison.Ordinal)
        && grant.StartsWith("Equipped creatures you control gain ", StringComparison.Ordinal)
        && PumpParagraph().Match(pump) is { Success: true } match ? match : null;

    [GeneratedRegex(@"^Target creature(?: you control)? gets (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and gains [a-z ]+)? until end of turn\.$")]
    private static partial Regex PumpParagraph();

    // CR 608.2b, 608.2c: the pump, then the Clue; with the target gone by then, neither.
    private static async Task PumpsThenMakesAClue(string name, int seats, string paragraph, bool leaves)
    {
        using var game = Game(seats, name);
        Table.Count();
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var other = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var (power, toughness) = (target.GetEffectivePower(), target.GetEffectiveToughness());
        var read = PumpParagraph().Match(paragraph);
        var (up, out2) = (int.Parse(read.Groups["p"].Value, CultureInfo.InvariantCulture),
            int.Parse(read.Groups["t"].Value, CultureInfo.InvariantCulture));

        game.Script(you).QueueTargets([target]);
        game.AddMana(you, SpellLines.Mana(Row(name).ManaCost));
        Assert.True(await game.CastAsync(you, InHand(game, name)));
        if (leaves) game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(leaves ? 0 : 1, you.Zones.Battlefield.CardsView.Count(card => card.Name == "Clue Token"));
        Assert.Equal((power, toughness), (other.GetEffectivePower(), other.GetEffectiveToughness()));
        if (leaves) return;
        Assert.Equal((power + up, toughness + out2), (target.GetEffectivePower(), target.GetEffectiveToughness()));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal((power, toughness), (target.GetEffectivePower(), target.GetEffectiveToughness()));
    }

    private static async Task ExilesBeforeCreatingTokens(string name, int seats, PredefinedTokenWords tokens)
    {
        using var game = Game(seats, name);
        Table.Count();
        var you = game.Alice;
        game.SetTurn(you);
        var spell = InHand(game, name);
        var library = you.Zones.Library.CardsView.Take(3).ToArray();
        var arrivals = game.Record<CardMovedEvent>();
        var made = tokens.Watch(game, you);
        game.AddMana(you, KeywordLines.Mana(Row(name).ManaCost));

        Assert.True(await game.CastAsync(you, spell));
        await game.ResolveAsync();

        made(1);
        Assert.All(library, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.All(library, card => Assert.Contains(card, ExilePlayPermission.PlayableLandsFromExile(you, game.Players)));
        var firstToken = arrivals.FindIndex(arrival => arrival.Card.Name == tokens.Name);
        Assert.True(firstToken >= 3);
        Assert.Equal(library, arrivals.Take(firstToken).Where(arrival => arrival.ToZone == ZoneType.Exile).Select(arrival => arrival.Card));
    }
}
