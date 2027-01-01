using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Abilities;
using Majik.Core.Keywords;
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
    internal override Task PlayCard(string name, Variant variant, int seats = 2) =>
        base.PlayCard(name, variant, variant == Variant.Copy
            && PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Any(line => PermanentBanGame.IsDetain(line.Text))
                ? Math.Max(3, seats) : seats);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        if (words == "incubate X twice, where X is the number of lands you control")
        {
            foreach (var seat in casters.Distinct())
                for (var i = 0; i < X; i++) Put(game, seat, "Forest");
            var incubations = game.Record<KeywordActionEvent>();
            string Show(IEnumerable<(Player Player, int Amount)> events) =>
                string.Join("|", events.Select(e => $"{e.Player.Id}:{e.Amount}").Order());
            return new(() => Show(incubations.Where(e => e.Action == KeywordActionFamilies.Incubate)
                    .Select(e => (e.Player, e.Amount))),
                Show(casters.SelectMany(seat => new[] { (seat, X), (seat, X) })));
        }
        if (words.StartsWith("detain ", StringComparison.Ordinal))
        {
            foe = game.Players.FirstOrDefault(seat => !casters.Contains(seat)) ?? foe;
            var first = PermanentBanGame.Druid(game, foe);
            var second = PermanentBanGame.Druid(game, foe);
            var chosen = words.Contains("up to two", StringComparison.Ordinal) ? new[] { first, second } : [first];
            var receipts = game.Record<KeywordActionEvent>();
            var effects = game.Services.Effects;
            return new(() => string.Join("|", receipts.Where(receipt => receipt.Action == KeywordActionFamilies.Detain)
                    .Select(receipt => chosen.All(target => receipt.Objects.Contains(target)
                        && effects.HasActivationRestriction(target)) ? receipt.Player.Name : "wrong detain")
                    .Order(StringComparer.Ordinal)),
                string.Join("|", casters.Select(seat => seat.Name).Order(StringComparer.Ordinal)))
            {
                Chosen = chosen,
                CheckAtResolution = () => chosen.All(target => effects.HasActivationRestriction(target)),
            };
        }
        if (words.Equals("suspect up to one target creature", StringComparison.OrdinalIgnoreCase))
        {
            var creature = (Permanent)Put(game, foe, "Grizzly Bears");
            var other = (Permanent)Put(game, foe, "Grizzly Bears");
            return new(() => $"{creature.IsSuspected}/{CombatAbilities.HasMenace(creature)}/{CombatAbilities.HasCantBlock(creature)}/{other.IsSuspected}",
                "True/True/True/False") { Slots = [new TargetSlot([creature], [creature, other])] };
        }
        if (words.EndsWith("can't block this turn. Goad them", StringComparison.Ordinal)
            || words.EndsWith("those creatures can't block", StringComparison.Ordinal))
            return ArrangeGoad(game, casters, foe, words);
        var action = FixedKeywordWords.Read(words)!;
        var target = action.Target is null ? null
            : (Permanent)Put(game, casters[0], action.Target == "land you control" ? "Forest" : "Grizzly Bears");
        foreach (var seat in casters.Distinct())
        {
            action.Arrange(game, seat);
            if (target is not null) game.Place(seat, "Forest", ZoneType.Library);
        }
        var seen = Observe(game, action, target);
        return new(() => string.Join(",", seen().Order()),
            string.Join(",", casters.Where(seat => target is null || seat == target.Controller)
                .Select(seat => Expected(action, seat)).Order()))
        {
            Chosen = target is null ? [] : [target],
        };
    }

    private static Board ArrangeGoad(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var targets = words.StartsWith("up to ", StringComparison.OrdinalIgnoreCase);
        var creatures = (targets ? Enumerable.Repeat(foe, 4) : game.Players)
            .Select(seat => (Permanent)Put(game, seat, "Grizzly Bears")).ToArray();
        var selected = targets ? creatures.Take(3).ToArray() : [];
        string View(bool expected) => string.Join("|", creatures.Select((creature, index) =>
        {
            var goaders = expected
                ? casters.Distinct().Where(seat => targets ? index < 3 : seat != creature.Controller).Select(seat => seat.Id).Order().ToArray()
                : (game.Game.GoaderIdsInTurnOrder(creature) ?? []).Order().ToArray();
            var banned = expected ? goaders.Length > 0 : game.Services.Effects.HasRestriction(creature, CombatRestriction.CannotBlock);
            return $"{string.Join(",", goaders)}:{banned}";
        }));
        return new(() => View(false), View(true))
        {
            Slots = targets ? [new TargetSlot(selected, creatures)] : null,
            CheckAtResolution = () => View(false) == View(true),
        };
    }

    private static string Expected(FixedKeywordWords action, Player seat) =>
        $"{action.Game.Id}:{seat.Id}:{action.Count}";

    private static Func<IEnumerable<string>> Observe(TestGame game, FixedKeywordWords action, Permanent? subject)
    {
        if (action.Game is RingKeywordGame)
        {
            var completed = game.Record<RingTemptedEvent>();
            return () => completed.Select(item => $"{action.Game.Id}:{item.Player.Id}:1");
        }
        if (action.Game is VentureKeywordGame)
        {
            var moves = game.Record<VentureMarkerMovedEvent>();
            var takes = game.Record<InitiativeTakenEvent>();
            return () => moves.Select(move => $"{action.Game.Id}:{move.Player.Id}:1")
                .Concat(takes.Select(take => $"unexpected initiative:{take.Taker.Id}"));
        }
        if (action.Game is InitiativeKeywordGame)
        {
            var takes = game.Record<InitiativeTakenEvent>();
            return () => takes.Select(take => $"{action.Game.Id}:{take.Taker.Id}:1");
        }
        var events = game.Record<KeywordActionEvent>();
        return () => events.Where(e => e.Action == action.Game.Id)
            .Select(e => subject is null || e.Subject == subject.Ref ? $"{e.Action}:{e.Player.Id}:{e.Amount}" : "wrong subject");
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
            return board.Slots is not { } slots
                ? board with { Chosen = [CounterSpellGame.Offer(game, casters[0], foe, counter.Text)!] }
                : board with { Slots = [new TargetSlot([CounterSpellGame.Offer(game, casters[0], foe, counter.Text)!], null), .. slots] };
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
        var suspect = PrintedLines.Of(row).Any(line => line.Text.StartsWith("Suspect ", StringComparison.Ordinal));
        var creature = suspect ? (Permanent)Put(game, foe, "Hill Giant") : null;
        var words = PrintedLines.Of(row).Select(line => FixedKeywordWords.Read(line.Text.TrimEnd('.')))
            .OfType<FixedKeywordWords>().SingleOrDefault();
        words?.Arrange(game, you);
        Func<IEnumerable<string>> actions = creature is not null
            ? () => creature.IsSuspected ? ["suspected"] : []
            : Observe(game, words!, subject: null);
        await Cast();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Empty(actions());

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, you);
        await Cast();
        await game.ResolveAsync();
        Assert.Equal(suspect ? "suspected" : Expected(words!, you), Assert.Single(actions()));

        async Task Cast()
        {
            var target = CounterSpellGame.Offer(game, you, foe, counter.Text)!;
            game.AddMana(you, KeywordLines.Mana(row.ManaCost));
            Assert.True(await game.CastAsync(you, card, creature is null ? [target] : [target, creature]));
        }
    }
}
