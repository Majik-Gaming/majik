using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of the partner family: the card is one of two commanders under partner (CR 702.124a, 702.124h).
/// The deck check accepts the pair and refuses it without the line; both start in the command zone and are cast from it;
/// tax and combat damage are counted for each commander (CR 903.8, 903.10a); and neither another controller, a copy nor
/// a third seat changes whose commanders they are (CR 903.3).
/// </summary>
internal static class PartnerGame
{
    private const string Rograkh = "Rograkh, Son of Rohgahh";
    private const string BruseTarl = "Bruse Tarl, Boorish Herder";
    private const string Bystander = "Isamaru, Hound of Konda";

    /// <summary>The second commander of <paramref name="name"/>'s games.</summary>
    internal static string PartnerOf(string name) => name == Rograkh ? BruseTarl : Rograkh;

    /// <summary>The deck check of the pair, with basic lands of each color of their identity.</summary>
    internal static IReadOnlyList<DeckProblem> Check(ICardRepository cards, params string[] commanders)
    {
        var identity = string.Concat(commanders.Select(c => cards.GetByName(c)!.ColorIdentity));
        var basic = identity.Contains('R') ? "Mountain" : identity.Contains('W') ? "Plains" : "Forest";
        DeckListEntry[] deck =
        [
            .. commanders.Select(c => new DeckListEntry(c, 1, IsCommander: true)),
            new(basic, 100 - commanders.Length),
        ];
        return DeckValidator.Check(deck, [], GameFormat.Commander, cards);
    }

    internal static async Task Plays(string name, Variant variant, bool omitLine = false)
    {
        var partner = PartnerOf(name);
        var repository = omitLine ? new WithoutPartnerLine(name) : (ICardRepository)EmbeddedCardRepository.Shared;
        Check(repository, name, partner).Should().BeEmpty($"{name} and {partner} both have partner (CR 702.124h)");

        var owns = variant switch { Variant.ControlChange => 1, Variant.ThreeSeats => 2, _ => 0 };
        // CR 903.3 — every seat of a Commander game has a commander.
        string[]?[] commanders = [.. Enumerable.Range(0, variant == Variant.ThreeSeats ? 3 : 2)
            .Select(seat => seat == owns ? new[] { name, partner } : [Bystander])];
        using var game = Table.New(variant, ScenarioKit.Library, commanders: commanders);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        // What a commander does as it enters is its other line's proof.
        game.Services.Triggers.AddAbilitySuppression(game, ability => ability is TriggeredAbility
            { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.EntersOrWatched { Watched: TriggerDef.SpellCast } } });
        var pair = game.CommandersOf(owner);
        pair.Select(c => c.Name).Should().Equal(name, partner);
        pair.Should().OnlyContain(c => c.Zone == ZoneType.Command, "CR 903.6: both start in the command zone");
        game.Game.Commanders.Of(owner).Should().HaveCount(2);

        game.SetTurn(owner);
        foreach (var card in pair) await CastFromTheCommandZone(game, owner, card, tax: 0);
        Casts(game, owner, pair).Should().Equal(1, 1);

        // CR 903.8 — the tax is that commander's: the other is still cast once.
        game.Services.Zones.MoveCard(pair[0], ZoneType.Battlefield, ZoneType.Command);
        game.SetTurn(owner, turn: 3);
        // Departure abilities belong to their own line. Finish them before the next sorcery-speed cast.
        await game.ResolveAsync();
        await CastFromTheCommandZone(game, owner, pair[0], tax: 2);
        Casts(game, owner, pair).Should().Equal(2, 1);

        var subject = (Permanent)pair[0];
        if (variant == Variant.Copy)
        {
            // CR 707.2, 903.3 — a copy is no commander, and its damage is counted for none.
            // What the copy does as it enters is its other line's proof.
            var triggers = game.Services.Triggers;
            var mark = triggers.PendingCount;
            using (game.Game.EnterScope())
                subject = TokenFactory.CreateCopies(subject, you, 1, game.Services.Zones).Single();
            triggers.Withdraw(triggers.QueuedSince(mark));
        }
        else if (variant == Variant.ControlChange)
        {
            game.Services.Effects.Register(ControlEffects.Gain(subject, you));
        }

        game.Game.Commanders.Of(owner).Select(c => c.Card).Should().BeEquivalentTo(pair.Select(c => c.InstanceId));
        game.Game.Commanders.Of(you).Should().HaveCount(ReferenceEquals(you, owner) ? 2 : 1, "CR 903.3");
        await AttackWith(game, table, subject);

        var defender = Defender(table);
        var counted = variant == Variant.Copy ? 0 : 40 - defender.LifeTotal;
        defender.LifeTotal.Should().BeLessThan(40, $"{subject.Name} dealt combat damage");
        game.Game.Commanders.CombatDamageDealt(pair[0].InstanceId, defender.Id).Should().Be(counted, "CR 903.10a");
        game.Game.Commanders.CombatDamageDealt(pair[1].InstanceId, defender.Id).Should().Be(0);
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, defender)))
        foreach (var card in pair)
            game.Game.Commanders.CombatDamageDealt(card.InstanceId, other.Id).Should().Be(0);
        game.Game.Commanders.Commanders.Should().HaveCount(2 + game.Players.Count - 1,
            "the pair and each other seat's one commander");
    }

    private static Player Defender(Table table) => table.Variant == Variant.ControlChange ? table.Owner : table.Foe;

    private static int[] Casts(TestGame game, Player owner, IReadOnlyList<Card> pair) =>
        [.. pair.Select(card => game.Game.Commanders.CastsFromCommandZone(card.InstanceId, owner.Id))];

    // The cast succeeds with the printed cost plus the tax and is refused with one mana less (CR 903.8, 601.2f-h).
    private static async Task CastFromTheCommandZone(TestGame game, Player owner, Card card, int tax)
    {
        var symbols = KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(card.Name)!.ManaCost);
        var mana = new string('C', tax) + symbols.Replace("0", "");
        if (mana.Length > 0)
        {
            if (mana.Length > 1) game.AddMana(owner, mana[1..]);
            (await game.CastAsync(owner, card)).Should().BeFalse($"{card.Name} is one mana short (CR 601.2h)");
            game.AddMana(owner, mana[..1]);
        }
        (await game.CastAsync(owner, card)).Should().BeTrue($"{card.Name} is cast from the command zone for {mana}");
        owner.ManaPool.IsEmpty.Should().BeTrue($"{mana} is paid");
        TargetItself(game, owner, card);
        // Alharu's entry targets "up to two other" creatures: none is chosen, as that line has its own proof (CR 601.2c).
        if (card.Name == "Alharu, Solemn Ritualist") game.Script(owner).QueueTargets([]);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task AttackWith(TestGame game, Table table, Permanent attacker)
    {
        using (game.Game.EnterScope())
            CountersService.Add(attacker, CounterType.PlusOnePlusOne, 3, byEffect: false);
        attacker.ClearSummoningSickness();
        TargetItself(game, table.You, attacker);
        game.Script(table.You).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, Defender(table))]));
        await game.RunTurnAsync(table.You, turn: 4);
    }

    // Bruse Tarl's enters-or-attacks trigger targets a creature its controller controls: Bruse Tarl (its other line).
    private static void TargetItself(TestGame game, Player player, ICard card)
    {
        if (card.Name == BruseTarl) game.Script(player).QueueTargets([card]);
    }

    /// <summary>The pool, with <paramref name="name"/>'s Partner line taken out of its text.</summary>
    internal sealed class WithoutPartnerLine(string name) : ICardRepository
    {
        private static readonly ICardRepository Pool = EmbeddedCardRepository.Shared;

        public CardEntity? GetByName(string card)
        {
            var row = Pool.GetByName(card);
            if (row is null || card != name) return row;
            return new CardEntity
            {
                Name = row.Name, TypeLine = row.TypeLine, ManaCost = row.ManaCost, ColorIdentity = row.ColorIdentity,
                Legalities = row.Legalities, Power = row.Power, Toughness = row.Toughness,
                OracleText = string.Join('\n', (row.OracleText ?? "").Split('\n').Where(l => !l.StartsWith("Partner", StringComparison.Ordinal))),
            };
        }

        public IReadOnlyList<CardEntity> Search(
            string? q, bool implementedOnly, int limit, IReadOnlyList<string>? colors = null,
            IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            Pool.Search(q, implementedOnly, limit, colors, types, cmcBuckets);

        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
            names.Select(GetByName).OfType<CardEntity>().ToList();

        public bool IsImplemented(string card) => Pool.IsImplemented(card);

        public void SetImplemented(string card, bool value) => Pool.SetImplemented(card, value);
    }
}
