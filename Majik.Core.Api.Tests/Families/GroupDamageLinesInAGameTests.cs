using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6518 — the family of an instant's or sorcery's printed line that is wholly "[this spell] deals N damage to each
/// [group] [and each player / each opponent]." (CR 120.4, 608.2h). Every card with a definition that prints such a line
/// is cast in a real game of three seats, each with the same board; who is dealt what is judged by the table below,
/// written from the printed words and not taken from the family. A wording with no entry fails: add the entry with the
/// card. The citation is <c>family:group-damage(fixed;2;each creature)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("group-damage")]
public sealed class GroupDamageLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new GroupDamageLinesInAGameTests().EveryGroupDamageLine_DealsExactlyThePrintedRecipients_InOneEvent(name));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("group-damage");

    /// <summary>The X announced for a card that has one.</summary>
    private const int X = 3;

    private sealed record Member(string Name, string Types, string Has = "")
    {
        public bool With(string word) => Has.Split(' ').Contains(word);
        public bool Creature => Types.Split(' ').Contains("creature");
        public bool Planeswalker => Types == "planeswalker";
    }

    private const string TokenName = "Bear token";

    private static readonly Member[] Board =
    [
        new("Grizzly Bears", "creature"),
        new("Elite Vanguard", "creature"),
        new("Hill Giant", "creature"),
        new("Serra Angel", "creature", "flying"),
        new("Shivan Dragon", "creature", "flying dragon"),
        new("Spirit en-Dal", "creature", "shadow"),
        new("Wu Light Cavalry", "creature", "horsemanship"),
        new("Brazen Buccaneers", "creature", "pirate"),
        new("Leatherback Baloth", "creature", "beast"),
        new("Ornithopter", "artifact creature", "flying artifact"),
        new("Darksteel Myr", "artifact creature", "artifact"),
        new(TokenName, "creature", "token"),
        new("Karn Liberated", "planeswalker"),
        new("Azorius Guildgate", "land", "gate"),
        new("Boros Guildgate", "land", "gate"),
        new("Sol Ring", "artifact"),
    ];

    /// <summary>A permanent of the board, and its part in the combat of the wordings that name one.</summary>
    private sealed record Entry(Player Seat, Member Member, Permanent Permanent, bool Attacking = false, bool Blocked = false, bool Blocking = false);

    /// <param name="Amount">The damage; 0 stands for the announced X.</param>
    /// <param name="Takes">Whether the printed words name the permanent; <c>opposing</c> is another seat at this free-for-all table.</param>
    /// <param name="Players">"and each player".</param>
    /// <param name="AmountPerSeat">The number of counted permanents each seat contributes to a battlefield-wide amount.</param>
    private sealed record Printed(int Amount, Func<Entry, bool, bool> Takes, bool Players = false, int AmountPerSeat = 0,
        bool Opponents = false);

    private static bool Creature(Entry e) => e.Member.Creature;
    private static bool Flier(Entry e) => Creature(e) && e.Member.With("flying");
    private static bool Walker(Entry e) => Creature(e) && !e.Member.With("flying");

    /// <summary>The printed line after "deals ".</summary>
    private static readonly Dictionary<string, Printed> Table = new(StringComparer.Ordinal)
    {
        ["1 damage to each attacking creature."] = new(1, (e, _) => e.Attacking),
        ["1 damage to each opponent and each creature and planeswalker they control."]
            = new(1, (e, opposing) => (Creature(e) || e.Member.Planeswalker) && opposing, Opponents: true),
        ["1 damage to each opponent and each creature they control."] = new(1, (e, opposing) => Creature(e) && opposing, Opponents: true),
        ["1 damage to each creature and each player."] = new(1, (e, _) => Creature(e), Players: true),
        ["1 damage to each creature with flying and each player."] = new(1, (e, _) => Flier(e), Players: true),
        ["1 damage to each creature without flying and each player."] = new(1, (e, _) => Walker(e), Players: true),
        ["1 damage to each creature without flying."] = new(1, (e, _) => Walker(e)),
        ["1 damage to each creature your opponents control."] = new(1, (e, opposing) => Creature(e) && opposing),
        ["1 damage to each white and/or blue creature."] = new(1, (e, _) => Creature(e)
            && CurrentCharacteristics.Colors(e.Permanent).Overlaps([ManaColor.White, ManaColor.Blue])),
        ["1 damage to each creature."] = new(1, (e, _) => Creature(e)),
        ["13 damage to each creature."] = new(13, (e, _) => Creature(e)),
        ["2 damage to each creature except for creatures you control with flying."] = new(2, (e, opposing) => Creature(e) && (opposing || !Flier(e))),
        ["2 damage to each creature and each player."] = new(2, (e, _) => Creature(e), Players: true),
        ["2 damage to each creature with flying."] = new(2, (e, _) => Flier(e)),
        ["2 damage to each creature with shadow."] = new(2, (e, _) => Creature(e) && e.Member.With("shadow")),
        ["2 damage to each creature without flying."] = new(2, (e, _) => Walker(e)),
        ["2 damage to each creature."] = new(2, (e, _) => Creature(e)),
        ["2 damage to each non-Dragon creature."] = new(2, (e, _) => Creature(e) && !e.Member.With("dragon")),
        ["2 damage to each non-Pirate creature."] = new(2, (e, _) => Creature(e) && !e.Member.With("pirate")),
        ["2 damage to each nonartifact creature."] = new(2, (e, _) => Creature(e) && !e.Member.With("artifact")),
        ["3 damage to each blocking creature and each blocked creature."] = new(3, (e, _) => e.Blocking || e.Blocked),
        ["3 damage to each creature and each player."] = new(3, (e, _) => Creature(e), Players: true),
        ["3 damage to each creature with flying and each player."] = new(3, (e, _) => Flier(e), Players: true),
        ["3 damage to each creature."] = new(3, (e, _) => Creature(e)),
        ["3 damage to each nontoken creature."] = new(3, (e, _) => Creature(e) && !e.Member.With("token")),
        ["4 damage to each creature."] = new(4, (e, _) => Creature(e)),
        ["4 damage to each creature and each planeswalker."] = new(4, (e, _) => Creature(e) || e.Member.Planeswalker),
        ["4 damage to each creature with flying."] = new(4, (e, _) => Flier(e)),
        ["5 damage to each creature with flying."] = new(5, (e, _) => Flier(e)),
        ["6 damage to each untapped creature."] = new(6, (e, _) => Creature(e) && !e.Permanent.IsTapped),
        ["6 damage to each creature and each player."] = new(6, (e, _) => Creature(e), Players: true),
        ["X damage to each creature with flying and each player."] = new(0, (e, _) => Flier(e), Players: true),
        ["X damage to each creature with flying."] = new(0, (e, _) => Flier(e)),
        ["X damage to each creature with horsemanship and each player."]
            = new(0, (e, _) => Creature(e) && e.Member.With("horsemanship"), Players: true),
        ["X damage to each creature without flying and each planeswalker."] = new(0, (e, _) => Walker(e) || e.Member.Planeswalker),
        ["X damage to each creature without flying and each player, where X is the number of Beasts on the battlefield."]
            = new(0, (e, _) => Walker(e), Players: true, AmountPerSeat: 1), // one Baloth a seat
        ["X damage to each creature without flying and each player."] = new(0, (e, _) => Walker(e), Players: true),
        ["X damage to each creature without horsemanship and each player."]
            = new(0, (e, _) => Creature(e) && !e.Member.With("horsemanship"), Players: true),
        ["X damage to each creature, where X is the number of Gates you control."] = new(2, (e, _) => Creature(e)),
        ["X damage to each creature, where X is the number of creatures on the battlefield."]
            = new(0, (e, _) => Creature(e), AmountPerSeat: 12), // twelve creatures a seat
        ["X damage to each creature."] = new(0, (e, _) => Creature(e)),
        ["X damage to each nonartifact creature and each player."] = new(0, (e, _) => Creature(e) && !e.Member.With("artifact"), Players: true),
    };

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryGroupDamageLine_DealsExactlyThePrintedRecipients_InOneEvent(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        var words = line.Text[(line.Text.IndexOf(" deals ", StringComparison.Ordinal) + " deals ".Length)..];
        Table.Should().ContainKey(words, $"the group {name} prints is written out in this test");
        var printed = Table[words];
        var combat = words.Contains("attacking", StringComparison.Ordinal) || words.Contains("blocking", StringComparison.Ordinal);

        using var game = new TestGame(carol: new());
        NodePilot.Table.Count();
        var board = new List<Entry>();
        foreach (var seat in game.Players)
        {
            foreach (var member in Board) board.Add(new Entry(seat, member, await Arrive(game, seat, member)));
        }
        if (words.Contains("untapped", StringComparison.Ordinal))
            foreach (var seat in game.Players) Find(board, seat, "Hill Giant").Permanent.Tap();
        if (words.Contains("white and/or blue", StringComparison.Ordinal))
            foreach (var seat in game.Players)
            {
                var dual = new Member("Fixture White-Blue", "creature", "white blue");
                var twin = CardDefinition.Creature(dual.Name, "{W}{U}", 2, 2).Build();
                board.Add(new Entry(seat, dual, (Permanent)game.Place(seat, DefinitionBuild.Build(twin, seat))));
                var blue = new Member("Fixture Blue", "creature", "blue");
                var flyer = CardDefinition.Creature(blue.Name, "{U}", 2, 2).Build();
                board.Add(new Entry(seat, blue, (Permanent)game.Place(seat, DefinitionBuild.Build(flyer, seat))));
            }

        if (combat)
        {
            game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
            var blocked = Find(board, game.Bob, "Grizzly Bears");
            var unblocked = Find(board, game.Bob, "Elite Vanguard");
            var blocker = Find(board, game.Alice, "Hill Giant");
            LiveAttack.Declare(game.Bob, game.Alice, blocked.Permanent, unblocked.Permanent);
            LiveAttack.Block(blocker.Permanent, blocked.Permanent);
            board[board.IndexOf(blocked)] = blocked with { Attacking = true, Blocked = true };
            board[board.IndexOf(unblocked)] = unblocked with { Attacking = true };
            board[board.IndexOf(blocker)] = blocker with { Blocking = true };
        }

        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var hasX = row.ManaCost!.Contains("{X}", StringComparison.Ordinal);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost
            .Replace("/P}", "}", StringComparison.Ordinal)
            .Replace("{X}", hasX ? $"{{{X}}}" : "", StringComparison.Ordinal)));
        if (hasX) game.Script(game.Alice).QueueX(X);
        var hits = game.Record<DamageDealtEvent>();
        // Another paragraph's "up to one target": none is chosen, so the damage is all the spell does.
        if (row.OracleText!.Contains("up to one target", StringComparison.Ordinal)) game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        var named = board.Where(e => e.Permanent.IsPresentOnBattlefield && printed.Takes(e, e.Seat != game.Alice))
            .Select(e => (object)e.Permanent).ToList();
        await game.ResolveAsync();

        var amount = printed switch
        {
            { AmountPerSeat: > 0 } => printed.AmountPerSeat * game.Players.Count,
            { Amount: 0 } => X,
            _ => printed.Amount,
        };
        if (printed.Players) named.AddRange(game.Players);
        if (printed.Opponents) named.AddRange(game.Players.Where(seat => seat != game.Alice));
        named.Should().NotBeEmpty($"the board has something {name} names");
        var dealt = hits.Select(h => (object?)h.TargetPlayer ?? h.TargetCard!).ToList();
        dealt.Should().HaveSameCount(named, $"{name} names {named.Count}");
        dealt.Should().OnlyHaveUniqueItems().And.OnlyContain(r => named.Contains(r), $"{name} names them and no one else");
        hits.Should().OnlyContain(h => h.Amount == amount, $"{name} deals {amount}");
    }

    private static Entry Find(List<Entry> board, Player seat, string name) => board.Single(e => e.Seat == seat && e.Member.Name == name);

    private static async Task<Permanent> Arrive(TestGame game, Player seat, Member member) =>
        member.With("token")
            ? TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2,
                Subtypes: [CardSubtype.Bear], Colors: [ManaColor.Green]), seat, game.Services.Zones)
            : member.Planeswalker
                ? (Permanent)await game.EnterAsync(seat, member.Name)
                : (Permanent)game.Place(seat, member.Name);
}
