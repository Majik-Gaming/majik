using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="TargetedDamageFamily"/> (#6121): an instant or a sorcery whose only paragraph is "~ deals N
/// damage to target creature." is cast by name at a creature, in the seating a scenario says (line-shape proof design 4.6), and
/// resolved. The spell is the source: it deals N damage once to the creature it was aimed at, noncombat, and to nothing else
/// (CR 115.1a, 120.1, 120.2, 120.3e), whoever owns, casts or copies it (CR 108.3, 109.5, 707.10). A creature with the toughness
/// to survive keeps the damage marked until cleanup; one without it is destroyed by state-based actions (CR 120.3e, 704.5g).
/// The expectations come from the printed amount, the target's printed toughness and who cast the spell, never from the
/// engine's own reading of the line.
/// </summary>
internal static class TargetedDamageSpellGame
{
    private static readonly TargetedDamageFamily Family = (TargetedDamageFamily)FamilyRegistry.LineFamily(TargetedDamageFamily.FamilyName);

    /// <summary>The creatures the spell is aimed at, with their printed toughness: one that outlasts every claimed amount and
    /// one that does not outlast any of them.</summary>
    internal static readonly (string Name, int Toughness)[] Victims = [("Wall of Stone", 8), ("Grizzly Bears", 2)];

    internal static int AmountOf(string name) =>
        TargetedDamageProof.AmountOf(ReadingOf(name));

    private static LineReading ReadingOf(string name) =>
        Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which.Reading;

    internal static string Mana(CardEntity row) =>
        FaceCast.PoolMana(row.ManaCost?.Replace("{R/W}", "{W}", StringComparison.Ordinal));

    internal static Permanent PutInCombat(TestGame game, Permanent victim, bool blocker, Player otherSeat)
    {
        var other = (Permanent)game.Place(otherSeat, blocker ? "Grizzly Bears" : "Wall of Stone");
        var attacker = blocker ? other : victim;
        var defender = blocker ? victim : other;
        LiveAttack.Declare(attacker.Controller!, defender.Controller!, attacker);
        LiveAttack.Block(defender, attacker);
        return other;
    }

    /// <summary>Who casts the spell and who copies it under a variant: the copier is only a seat of <see cref="Variant.Copy"/>.</summary>
    private static (Player Caster, Player? Copier) Roles(Table table) =>
        table.Variant == Variant.Copy ? (table.Owner, table.You) : (table.You, null);

    /// <summary>One game of the card under <paramref name="variant"/>, once at a creature that survives it and once at a creature
    /// that does not.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        if (RecipientDamageSpellGame.Handles(ReadingOf(name)))
        {
            await RecipientDamageSpellGame.Plays(name, variant);
            return;
        }
        foreach (var (victimName, toughness) in Victims) await PlaysAt(name, variant, victimName, toughness);
    }

    private static async Task PlaysAt(string name, Variant variant, string victimName, int toughness)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var amount = AmountOf(name);
        var combat = TargetedDamageProof.IsCombat(ReadingOf(name));
        var sorcery = LineText.IsA(row, "Sorcery");

        using var game = Table.New(variant, CascadeKeywordProofTests.ReadsCascade(row) ? [] : ScenarioKit.Library);
        var table = Table.Of(game);
        var (caster, copier) = Roles(table);
        var hasRole = SpellParagraphsInAGameTests.DamagesThenCreatesARole(name);
        if (hasRole)
        {
            game.Script(caster).OtherTargets = NoOptionalRole;
            if (copier is not null) game.Script(copier).OtherTargets = NoOptionalRole;
        }
        var seats = game.Players.ToList();
        var victimSeat = seats.First(p => !ReferenceEquals(p, caster));
        // A sorcery is cast in its caster's own main phase; an instant at the seat the scenario puts the controller in.
        if (sorcery || variant == Variant.Copy) game.SetTurn(caster);

        var victim = (Permanent)game.Place(victimSeat, victimName);
        var bystanders = seats.Select(p => (Permanent)game.Place(p, "Wall of Stone")).ToList();
        var combatOther = combat ? PutInCombat(game, victim, blocker: toughness > 2,
            seats.First(p => p != victimSeat && (variant != Variant.ThreeSeats || p != caster))) : null;
        var hits = game.Record<DamageDealtEvent>();
        var payment = ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
        var before = Snapshot.Of(game);
        var victimRef = victim.Ref;
        ObjectRef? source = null;

        Card spell;
        if (variant == Variant.Copy)
        {
            // CR 707.10: the owner casts it, the other player copies it with the same target; the copy is controlled by the copier.
            await ScenarioKit.CastAndCopy(game, caster, copier!, name, Mana(row), victim);
            spell = caster.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
        }
        else if (!ReferenceEquals(table.Owner, table.You))
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(table.Owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, caster, PermittedCastPrice.ItsManaCost);
            game.AddMana(caster, Mana(row));
            game.Script(caster).QueueTargets([victim]);
            var way = PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue(
                $"{name} is cast from exile by {caster.Name} ({CardImplementation.RefusalOf(spell)?.Reason})");
            hits.Should().BeEmpty("damage is dealt as the spell resolves, not as it is cast (CR 608.2)");
            source = spell.Ref;
            await game.ResolveAsync();
        }
        else
        {
            spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, Mana(row));
            (await game.CastAsync(caster, spell, victim)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
            caster.ManaPool.IsEmpty.Should().BeTrue("the whole printed cost was paid");
            source = spell.Ref;
            hits.Should().BeEmpty("damage is dealt as the spell resolves, not as it is cast (CR 608.2)");
            var requests = game.Script(caster).TargetRequestsSeen;
            requests.Should().HaveCount(hasRole ? 2 : 1);
            var request = requests[0];
            (request.Description, request.MinTargets, request.MaxTargets).Should().Be(
                (combat ? "target attacking or blocking creature" : "target creature", 1, 1));
            var candidates = combatOther is null ? bystanders.Prepend(victim) : new[] { victim, combatOther };
            if (!combat && payment is Permanent { } paid && paid.HasType(CardType.Creature))
                candidates = candidates.Append(paid);
            request.LegalCandidates.Should().BeEquivalentTo(candidates,
                "a creature of any seat and no player (CR 115.1a, 115.4)");
            await game.ResolveAsync();
        }

        // The spell resolves once for the card and once more for a copy of it; the first creature-killing hit leaves the
        // second spell with no legal target (CR 608.2b), and a creature that outlasts both takes them both.
        var spells = variant == Variant.Copy ? 2 : 1;
        var expected = Enumerable.Range(1, spells).TakeWhile(n => (n - 1) * amount < toughness).Count();
        hits.Should().HaveCount(expected, $"{name} deals its damage once for each of its spells that still has its target");
        hits.Should().OnlyContain(h => h.Amount == amount && h.DamageType == DamageType.Spell && ReferenceEquals(h.TargetCard, victim)
            && ReferenceEquals(h.SourceCard, spell));
        var total = expected * amount;
        if (total >= toughness)
            victim.Zone.Should().Be(ZoneType.Graveyard, $"{total} damage is lethal to a creature of toughness {toughness} (CR 120.3e, 704.5g)");
        else
        {
            victim.Zone.Should().Be(ZoneType.Battlefield);
            victim.MarkedDamage.Should().Be(total);
        }

        bystanders.Should().OnlyContain(b => b.Zone == ZoneType.Battlefield && b.MarkedDamage == 0, "only the chosen creature was damaged");
        if (combatOther is not null) combatOther.MarkedDamage.Should().Be(0);
        var history = game.Services.TurnState;
        if (source is { } sourceRef) history.WasDealtDamageBy(victimRef, sourceRef, combat: false).Should().BeTrue();
        game.Players.Should().OnlyContain(p => p.LifeTotal == 20 && !p.HasLost);
        table.Owner.Zones.Graveyard.GetCards().Should().Contain(spell, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
        if (copier is not null)
            copier.Zones.Graveyard.GetCards().Select(c => c.Name).Should().NotContain(name,
                "a copy of a spell is no card, and is not put into a graveyard (CR 707.10a)");
        var after = Snapshot.Of(game);
        foreach (var seat in seats.Where(p => !ReferenceEquals(p, victimSeat) && !ReferenceEquals(p, caster) && !ReferenceEquals(p, copier)))
            ScenarioKit.Unchanged(before, after, seats.IndexOf(seat));
    }

    private static IReadOnlyList<object> NoOptionalRole(TargetRequest request)
    {
        request.MinTargets.Should().Be(0);
        return [];
    }

    /// <summary>CR 400.7, 608.2b: the creature leaves and returns while the spell waits, so it is a new object that is not the one
    /// the spell was aimed at: the spell does not resolve and nothing is damaged; the same card cast again at the new object is a
    /// new spell that resolves once.</summary>
    internal static async Task TargetReturnsThenCastAgain(string name, Variant variant)
    {
        _ = variant;
        if (RecipientDamageSpellGame.Handles(ReadingOf(name)))
        {
            await RecipientDamageSpellGame.TargetReturnsThenCastAgain(name);
            return;
        }
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var amount = AmountOf(name);
        var combat = TargetedDamageProof.IsCombat(ReadingOf(name));
        using var game = Table.New(Variant.Plain, CascadeKeywordProofTests.ReadsCascade(row) ? [] : ScenarioKit.Library);
        var (you, foe) = (game.Alice, game.Bob);
        if (SpellParagraphsInAGameTests.DamagesThenCreatesARole(name)) game.Script(you).OtherTargets = NoOptionalRole;
        game.SetTurn(you);
        var wall = (Permanent)game.Place(foe, "Wall of Stone");
        var attacker = combat ? PutInCombat(game, wall, blocker: true, you) : null;
        var hits = game.Record<DamageDealtEvent>();

        var spell = game.Place(you, name, ZoneType.Hand);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        game.AddMana(you, Mana(row));
        (await game.CastAsync(you, spell, wall)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        var first = wall.Ref;
        game.Leave(wall, ZoneType.Hand);
        game.Enter(foe, wall);
        wall.Ref.Should().NotBe(first, "a creature that returns is a new object (CR 400.7)");
        await game.ResolveAsync();

        hits.Should().BeEmpty("the spell's only target is illegal, so none of it happens (CR 608.2b)");
        wall.MarkedDamage.Should().Be(0);
        spell.Zone.Should().Be(ZoneType.Graveyard, "a spell with no legal target is removed from the stack");

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        if (attacker is not null) LiveAttack.Block(wall, attacker);
        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        game.AddMana(you, Mana(row));
        (await game.CastAsync(you, spell, wall)).Should().BeTrue("the card in its new zone is a new object, cast as a new spell");
        await StormKeywordProofTests.CounterStormForTheSpellBody(game, spell, foe);
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle("it deals its damage once, not once for each time the card was cast").Subject;
        (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((spell, wall, amount));
        foe.Zones.Hand.GetCards().Should().BeEmpty();
    }
}
