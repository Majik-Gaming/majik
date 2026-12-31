using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KeywordActionSpellGame : BoardSpellGame
{
    internal override string Row => "keyword-action";
    internal override string Words => "target creature you control explores";
    internal override IEnumerable<string> OtherWords =>
        ["target creature an opponent controls explores", "target creature you control explores twice", "bolster 2", "blight 2"];
    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var action = FixedKeywordWords.Read(words)!;
        var target = action.Target is null ? null
            : (Permanent)Put(game, casters[0], action.Target == "land you control" ? "Forest" : "Grizzly Bears");
        foreach (var seat in casters.Distinct())
        {
            action.Arrange(game, seat);
            if (target is not null) game.Place(seat, "Forest", ZoneType.Library);
        }
        var events = game.Record<KeywordActionEvent>();
        string Expected(Player seat) => $"{action.Game.Id}:{seat.Id}:{action.Count}";
        return new(() => string.Join(",", events.Where(e => e.Action == action.Game.Id)
                .Select(e => target is null || e.Subject == target.Ref ? $"{e.Action}:{e.Player.Id}:{e.Amount}" : "wrong subject").Order()),
            string.Join(",", casters.Where(seat => target is null || seat == target.Controller).Select(Expected).Order()))
        {
            Chosen = target is null ? [] : [target],
        };
    }

    // When the copy removes the shared target, only the copy resolves (CR 608.2b, 707.10c).
    private protected override Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words)
    {
        var printed = PrintedLines.Of(card);
        var counter = CounterParagraph(card);
        var removesTarget = counter is not null || printed.Any(line =>
            line.Text.StartsWith("Return target ", StringComparison.Ordinal)
            && line.Text.EndsWith(" to its owner's hand.", StringComparison.Ordinal));
        IReadOnlyList<Player> resolves = removesTarget && casters.Count == 2 && casters[0] != casters[1] ? [casters[1]] : casters;
        var board = Arrange(game, resolves, foe, words);
        var family = InstructionSpellInAGameTests.Family;
        if (counter is not null && family.Read(card, counter) is null)
            return board with { Chosen = [CounterSpellGame.Offer(game, casters[0], foe, counter.Text)!] };
        var stat = new TargetCreatureGetsFamily();
        if (printed.Any(line => stat.Read(card, line) is not null))
            return board with { Chosen = [Put(game, foe, "Grizzly Bears")] };
        var returns = new GraveyardReturnSpellFamily();
        if (printed.Any(line => returns.Read(card, line) is { } read
            && returns.DefineSpell(read) is { Targets: [{ Min: 0 }] }))
            return board with { Slots = [new TargetSlot([], null)] };
        return board;
    }

    private static PrintedLine? CounterParagraph(CardEntity card) => PrintedLines.Of(card)
        .FirstOrDefault(line => line.Text.StartsWith("Counter target spell", StringComparison.Ordinal));

    internal override async Task CounteredThenCastAgain(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (CounterParagraph(row) is not { } counter)
        {
            await base.CounteredThenCastAgain(name, variant);
            return;
        }

        using var game = Table.New(variant, ScenarioKit.Library, atLeast: 2);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        var actions = game.Record<KeywordActionEvent>();
        await Cast();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Empty(actions);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, you);
        await Cast();
        await game.ResolveAsync();
        var words = PrintedLines.Of(row).Select(line => FixedKeywordWords.Read(line.Text.TrimEnd('.')))
            .OfType<FixedKeywordWords>().Single();
        var resolved = Assert.Single(actions, e => e.Action == words.Game.Id);
        Assert.Same(you, resolved.Player);
        Assert.Equal(words.Count, resolved.Amount);

        async Task Cast()
        {
            var target = CounterSpellGame.Offer(game, you, foe, counter.Text)!;
            game.AddMana(you, KeywordLines.Mana(row.ManaCost));
            Assert.True(await game.CastAsync(you, card, target));
        }
    }
}
