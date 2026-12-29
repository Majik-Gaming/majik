using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="TargetedDamageFamily"/> for a recipient other than "creature" or a creature in combat, and
/// for an announced X: every seat has the same board (a red wall, a green bear, a blue flyer, a white creature, a
/// planeswalker and a land), and the spell offers exactly the objects and players its words name (CR 115.1a, 115.4). It deals
/// its damage once to the one chosen and to nothing else, noncombat and from the spell itself (CR 120.1, 120.2): marked on a
/// creature, loyalty from a planeswalker, life from a player (CR 120.3a, 120.3c, 120.3e).
/// </summary>
internal static class RecipientDamageSpellGame
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetedDamageFamily.FamilyName);

    /// <summary>The X announced for a spell that deals X damage (CR 601.2b).</summary>
    internal const int ChosenX = 3;

    private const string Wall = "Wall of Stone";
    private const string Bears = "Grizzly Bears";
    private const string Flyer = "Air Elemental";
    private const string Lions = "Savannah Lions";
    private const string Walker = "Karn Liberated";
    /// <summary>The word for the victim seat's player in a kind's list of victims.</summary>
    internal const string APlayer = "player";

    private static readonly string[] Board = [Wall, Bears, Flyer, Lions, Walker, "Forest"];

    private static int Survives(string victim) => victim switch
    {
        Wall => 8,
        Bears => 2,
        Flyer => 4,
        Lions => 1,
        Walker => 6,
        _ => 20,
    };

    /// <summary>What a kind may target: the permanents by name, which players, and the victims a game aims at.</summary>
    internal sealed record Shape(string Phrase, string[] Legal, bool You, bool Opponents, string[] Victims);

    internal static Shape ShapeOf(string kind) => kind switch
    {
        "creature" => new("target creature", [Wall, Bears, Flyer, Lions], false, false, [Wall, Bears]),
        "creature-or-planeswalker" => new("target creature or planeswalker", [Wall, Bears, Flyer, Lions, Walker], false, false,
            [Wall, Walker]),
        "creature-with-flying" => new("target creature with flying", [Flyer], false, false, [Flyer]),
        "creature-without-flying" => new("target creature without flying", [Wall, Bears, Lions], false, false, [Wall, Bears]),
        "nonred-creature" => new("target nonred creature", [Bears, Flyer, Lions], false, false, [Bears, Flyer]),
        "nonwhite-creature" => new("target nonwhite creature", [Wall, Bears, Flyer], false, false, [Wall, Bears]),
        "white-or-blue-creature" => new("target white or blue creature", [Flyer, Lions], false, false, [Flyer, Lions]),
        "player-or-planeswalker" => new("target player or planeswalker", [Walker], true, true, [APlayer, Walker]),
        "opponent-or-planeswalker" => new("target opponent or planeswalker", [Walker], false, true, [APlayer, Walker]),
        TargetedDamageFamily.AnyTargetKind => new("any target", [Wall, Bears, Flyer, Lions, Walker], true, true,
            [APlayer, Wall, Walker]),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no game is written for this recipient"),
    };

    internal static string KindOf(LineReading reading) => reading.Parameters.Split(';')[2];

    internal static bool Handles(LineReading reading) =>
        KindOf(reading) is not (TargetedDamageFamily.CombatCreature or TargetedDamageFamily.Creature) || IsX(reading);

    internal static bool IsX(LineReading reading) => reading.Parameters.Split(';')[1] == "X";

    internal static LineReading ReadingOf(string name) =>
        Family.LinesOf(name)
            .Should().ContainSingle($"{name} prints the line once").Which.Reading;

    private static int AmountOf(LineReading reading) => IsX(reading) ? ChosenX : TargetedDamageProof.AmountOf(reading);

    private static string ManaFor(FaceCast face) =>
        FaceCast.PoolMana(face.ManaCost!.Replace("{X}", $"{{{ChosenX}}}", StringComparison.Ordinal));

    /// <summary>The board of every seat, and the candidates <paramref name="shape"/> names on it for a spell
    /// <paramref name="caster"/> casts.</summary>
    internal static async Task<(Dictionary<(Player, string), Permanent> Placed, List<object> Legal)> SetBoard(
        TestGame game, Shape shape, Player caster)
    {
        var placed = new Dictionary<(Player, string), Permanent>();
        var legal = new List<object>();
        foreach (var seat in game.Players)
        {
            foreach (var card in Board)
            {
                var permanent = card == Walker
                    ? (Permanent)await game.EnterAsync(seat, card)
                    : (Permanent)game.Place(seat, card);
                placed[(seat, card)] = permanent;
                if (shape.Legal.Contains(card)) legal.Add(permanent);
            }
            if (ReferenceEquals(seat, caster) ? shape.You : shape.Opponents) legal.Add(seat);
        }
        return (placed, legal);
    }

    /// <summary>What was dealt: once for each spell that still had its target, and nothing elsewhere.</summary>
    internal static void Dealt(
        TestGame game, List<DamageDealtEvent> hits, ICard spell, object target, string victim, int amount, int spells,
        Dictionary<(Player, string), Permanent> placed, ICard? splitCopy = null)
    {
        var toughness = Survives(victim);
        var expected = Enumerable.Range(1, spells).TakeWhile(n => (n - 1) * amount < toughness).Count();
        hits.Should().HaveCount(expected, "the damage is dealt once for each spell that still has its target");
        hits.Should().OnlyContain(h => h.Amount == amount && h.DamageType == DamageType.Spell);
        for (var i = 0; i < hits.Count; i++) hits[i].SourceCard.Should().BeSameAs(i == 0 ? splitCopy ?? spell : spell);
        var total = expected * amount;
        if (target is Player player)
        {
            hits.Should().OnlyContain(h => ReferenceEquals(h.TargetPlayer, player));
            player.LifeTotal.Should().Be(20 - total, "damage to a player is lost life (CR 120.3a)");
        }
        else
        {
            var permanent = (Permanent)target;
            hits.Should().OnlyContain(h => ReferenceEquals(h.TargetCard, permanent));
            if (total >= toughness) permanent.Zone.Should().Be(ZoneType.Graveyard, $"{total} damage is lethal (CR 704.5g, 704.5i)");
            else if (victim == Walker) permanent.GetEffectiveLoyalty().Should().Be(toughness - total, "CR 120.3c");
            else (permanent.Zone, permanent.MarkedDamage).Should().Be((ZoneType.Battlefield, total), "CR 120.3e");
        }

        foreach (var ((_, card), other) in placed.Where(p => !ReferenceEquals(p.Value, target)))
        {
            other.Zone.Should().Be(ZoneType.Battlefield, "only the chosen target is damaged");
            other.MarkedDamage.Should().Be(0);
            if (card == Walker) other.GetEffectiveLoyalty().Should().Be(Survives(Walker));
        }
        game.Players.Where(p => !ReferenceEquals(p, target)).Should().OnlyContain(p => p.LifeTotal == 20);
    }

    /// <summary>One game of the card under <paramref name="variant"/> at each victim of its recipient.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        foreach (var victim in ShapeOf(KindOf(ReadingOf(name))).Victims) await PlaysAt(name, variant, victim);
    }

    private static async Task PlaysAt(string name, Variant variant, string victim)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = ReadingOf(name);
        var shape = ShapeOf(KindOf(reading));
        var amount = AmountOf(reading);
        var face = FaceCast.Printing(row, PrintedLines.Of(row).First(line => Family.Read(row, line) == reading));
        var sorcery = face.TypeLine.Contains("Sorcery", StringComparison.Ordinal);

        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (caster, copier) = variant == Variant.Copy ? (table.Owner, table.You) : (table.You, (Player?)null);
        if (sorcery || variant == Variant.Copy) game.SetTurn(caster);
        var (placed, legal) = await SetBoard(game, shape, caster);
        ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
        var victimSeat = game.Players.First(p => !ReferenceEquals(p, caster));
        object target = victim == APlayer ? victimSeat : placed[(victimSeat, victim)];
        var hits = game.Record<DamageDealtEvent>();
        var copies = variant == Variant.Copy && face.Half is not null ? game.Record<SpellCopiedEvent>() : null;
        if (IsX(reading)) game.Script(caster).QueueX(ChosenX);

        Card spell;
        // A copy of "target opponent" controlled by that opponent has no legal target unless a new one is chosen.
        var copyFizzles = variant == Variant.Copy && ReferenceEquals(target, copier) && !shape.You;
        if (copyFizzles)
        {
            spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, ManaFor(face));
            (await face.CastAsync(game, caster, spell, target)).Should().BeTrue();
            var original = game.Services.Stack.GetAll().Single();
            var reverberate = game.Place(copier!, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(copier!, "RR");
            game.Script(copier!).QueueTargets([original]);
            game.Script(copier!).QueueTargets([]); // keep the copied target
            (await game.CastAsync(copier!, reverberate)).Should().BeTrue();
            await game.ResolveAsync();
            spell = caster.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
        }
        else if (variant == Variant.Copy)
        {
            // CR 707.10, 707.2: the copy has the same target and the same announced X.
            spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, ManaFor(face));
            (await face.CastAsync(game, caster, spell, target)).Should().BeTrue();
            await ScenarioKit.CopyAndResolve(game, copier!, [target]);
            spell = caster.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
        }
        else
        {
            if (!ReferenceEquals(table.Owner, table.You))
            {
                // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
                spell = game.Place(table.Owner, name, ZoneType.Exile);
                ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
                game.AddMana(caster, ManaFor(face));
                game.Script(caster).QueueTargets([target]);
                var way = face.Half is null
                    ? PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost
                    : CastOptions.Candidates(caster, game.Context(caster)).Single(w => w.Card == spell && face.Matches(w)).Alternative;
                (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue(
                    $"{name} is cast from exile ({CardImplementation.RefusalOf(spell)?.Reason})");
            }
            else
            {
                spell = game.Place(caster, name, ZoneType.Hand);
                game.AddMana(caster, ManaFor(face));
                (await face.CastAsync(game, caster, spell, target)).Should().BeTrue(
                    $"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
            }
            caster.ManaPool.IsEmpty.Should().BeTrue("the whole cost, with X, was paid");
            hits.Should().BeEmpty("damage is dealt as the spell resolves (CR 608.2)");
            var request = game.Script(caster).TargetRequestsSeen.Should().ContainSingle().Subject;
            (request.Description, request.MinTargets, request.MaxTargets).Should().Be((shape.Phrase, 1, 1));
            request.LegalCandidates.Should().BeEquivalentTo(legal, "exactly what the words name is offered (CR 115.1a, 115.4)");
            await game.ResolveAsync();
        }

        // CR 707.10. A copied split half deals damage as the copied spell, with only that half's characteristics.
        var splitCopy = copies?.Should().ContainSingle().Which.Spell.Card;
        if (splitCopy is not null)
        {
            splitCopy.Should().NotBeSameAs(spell);
            splitCopy.Name.Should().Be(face.Name);
        }
        Dealt(game, hits, spell, target, victim, amount, variant == Variant.Copy && !copyFizzles ? 2 : 1, placed,
            copyFizzles ? null : splitCopy);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    /// <summary>CR 400.7, 608.2b: a permanent that leaves and returns while the spell waits is a new object, so nothing happens;
    /// the card cast again at it is a new spell that resolves once.</summary>
    internal static async Task TargetReturnsThenCastAgain(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = ReadingOf(name);
        var face = FaceCast.Printing(row, PrintedLines.Of(row).First(line => Family.Read(row, line) == reading));
        var shape = ShapeOf(KindOf(reading));
        var victim = shape.Victims.Last();
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var (placed, _) = await SetBoard(game, shape, you);
        var permanent = placed[(foe, victim)];
        var hits = game.Record<DamageDealtEvent>();

        var spell = game.Place(you, name, ZoneType.Hand);
        if (IsX(reading)) game.Script(you).QueueX(ChosenX);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        game.AddMana(you, ManaFor(face));
        (await face.CastAsync(game, you, spell, permanent)).Should().BeTrue($"{name} is cast");
        var first = permanent.Ref;
        game.Leave(permanent, ZoneType.Hand);
        game.Enter(foe, permanent);
        permanent.Ref.Should().NotBe(first, "a permanent that returns is a new object (CR 400.7)");
        await game.ResolveAsync();

        hits.Should().BeEmpty("the spell's only target is illegal, so none of it happens (CR 608.2b)");
        spell.Zone.Should().Be(ZoneType.Graveyard);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        if (IsX(reading)) game.Script(you).QueueX(ChosenX);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        game.AddMana(you, ManaFor(face));
        (await face.CastAsync(game, you, spell, permanent)).Should().BeTrue("the card in its new zone is a new object");
        await game.ResolveAsync();

        Dealt(game, hits, spell, permanent, victim, AmountOf(reading), 1, placed);
    }
}
