using System.Reflection;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Choose one —" (CR 601.2b, 700.2): every mode of every card the family reads, at two and four seats. A mode chosen on
/// the modal spell does what the same words do as a spell of their own, and what the printed words say
/// (<see cref="PrintedModeOutcome"/>: which objects they may target, and the whole table afterwards); so the other modes
/// do nothing.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ModalSpellFamily.FamilyName)]
public sealed class ModalSpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly Majik.Core.CardText.WholeLineFamily Family =
        FamilyRegistry.LineFamily(ModalSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(card => new ModalSpellInAGameTests().EveryModeDoesWhatItsWordsDoAlone(card));

    // What a mode may name: each side has creatures of several sizes and kinds, an artifact, an enchantment, a
    // planeswalker, graveyard cards and cards in hand.
    private static readonly string[] Battlefield =
        ["Grizzly Bears", "Wind Drake", "Craw Wurm", "Shivan Dragon", "Walking Corpse", "Ornithopter",
         "Glorious Anthem", "Jace Beleren",
         "Child of Night", "Sky Skiff", "Wall of Wood", "Swab Goblin"];
    private static readonly string[] Graveyard = ["Hill Giant", "Walking Corpse", "Lightning Bolt", "Forest"];
    private static readonly string[] Hand = ["Forest", "Lightning Bolt", "Grizzly Bears"];

    private static TestGame Game(int seats, string card, CardDefinition? definition)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null,
            definitions: definition is null ? null : new Dictionary<string, CardDefinition> { [card] = definition });
        Table.Count();
        foreach (var player in game.Players)
        {
            foreach (var name in Battlefield)
                // CR 306.5b, 704.5i: with its printed loyalty, or it would be put into the graveyard whatever the spell does.
                if (game.Place(player, name) is Permanent { Name: "Jace Beleren" } jace) jace.Counters.Add(CounterType.Loyalty, 3);
            foreach (var name in Graveyard) game.Place(player, name, ZoneType.Graveyard);
            foreach (var name in Hand) game.Place(player, name, ZoneType.Hand);
        }
        game.SetTurn(game.Alice);
        // "Creature tokens" needs a token on each side.
        if (EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!.Contains("Creature tokens", StringComparison.Ordinal))
        {
            using var scope = game.Game.EnterScope();
            foreach (var player in game.Players)
                TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Soldier], Colors: []), player,
                    game.Services.Zones);
        }
        return game;
    }

    private static CardDefinition DefinitionOf(string card) => typeof(CardDefinition).Assembly.GetTypes()
        .Where(t => Majik.Core.CardText.DefinitionGenerator.CardOfGenerated(t) == card)
        .Select(t => (CardDefinition)t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!)
        .Single();

    // The mode's words as a spell of their own, on a card of the same name, type and cost.
    private static CardDefinition Alone(CardDefinition modal, ModeDef mode)
    {
        var face = modal.Faces[0].Printed;
        var cost = face.ManaCost ?? "";
        var builder = face.Types.Contains(CardType.Instant)
            ? CardDefinition.Instant(modal.Name, cost) : CardDefinition.Sorcery(modal.Name, cost);
        foreach (var ability in modal.Faces[0].Abilities) builder.WithAbility(ability);
        builder.WithSpell(new SpellDef(mode.Targets, mode.Effect));
        return builder.Build();
    }

    // A spell of another player's for a counter mode to name (CR 701.6a): one of the kind its words say, so it is countered
    // and resolves nothing of its own. An artifact is cast on its caster's turn.
    private static async Task CastSpellToCounter(TestGame game, string words)
    {
        var (name, mana) = words.Contains("artifact", StringComparison.Ordinal) ? ("Howling Mine", "2")
            : words.Contains("multicolored", StringComparison.Ordinal) ? ("Lightning Helix", "RW")
            : words.Contains("blue", StringComparison.Ordinal) ? ("Opt", "U") : ("Shock", "R");
        game.SetTurn(game.Bob);
        var spell = game.Place(game.Bob, name, ZoneType.Hand);
        game.AddMana(game.Bob, mana);
        (await game.CastAsync(game.Bob, spell, name is "Howling Mine" or "Opt" ? [] : [game.Alice])).Should().BeTrue($"{name} is cast");
        game.SetTurn(game.Alice);
    }

    private static object[] Picks(TestGame game, Card spell, ModeDef mode)
    {
        var chooser = new TargetChooser(game.Alice, spell, SourceIsSpell: true);
        var context = game.Context(game.Alice);
        var picks = new List<object>();
        foreach (var spec in mode.Targets)
        for (var needed = 0; needed < Math.Max(1, spec.Min); needed++)
        {
            var pool = TargetEvaluator.Candidates(spec, context, chooser).ToList();
            // Harm goes to another player's, help to the caster's.
            var helps = mode.Effect.DescribeRecipientChange() is { Helps: true };
            var pick = pool.FirstOrDefault(c => !picks.Contains(c) && OwnedBy(c, game.Alice) == helps) ?? pool.FirstOrDefault(c => !picks.Contains(c));
            pick.Should().NotBeNull($"the mode \"{mode.Text}\" has a target on this board");
            picks.Add(pick!);
        }
        return [.. picks];
    }

    private static bool OwnedBy(object candidate, Player player) => candidate switch
    {
        Player other => ReferenceEquals(other, player),
        ICard held => ReferenceEquals(held.Controller ?? held.Owner, player),
        _ => false,
    };

    private static string Snapshot(TestGame game, Card spell)
    {
        var lines = new List<string>();
        foreach (var player in game.Players)
        {
            lines.Add($"{player.Name}: life {player.LifeTotal} library {player.Zones.Library.Count}");
            foreach (var zone in new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile })
                lines.Add(zone + ": " + string.Join(", ", player.Zones.GetZone(zone).GetCards()
                    .Where(card => !ReferenceEquals(card, spell))
                    .Select(card => card is Permanent permanent && zone == ZoneType.Battlefield
                        ? $"{card.Name} {(CurrentCharacteristics.IsCreature(card) ? $"{permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()}" : "")}"
                            + $" tapped={permanent.IsTapped} +1={permanent.Counters.Count(CounterType.PlusOnePlusOne)}"
                            + $" damage={(permanent is Creature creature ? creature.Damage : 0)} loyalty={permanent.Counters.Count(CounterType.Loyalty)}"
                            + $" trample={permanent.HasEffectiveKeyword("Trample")} flying={permanent.HasEffectiveKeyword("Flying")}"
                            + $" indestructible={permanent.HasEffectiveKeyword("Indestructible")} hexproof={permanent.HasEffectiveKeyword("Hexproof")}"
                            + $" haste={permanent.HasEffectiveKeyword("Haste")} first={permanent.HasEffectiveKeyword("First strike")}"
                            + $" double={permanent.HasEffectiveKeyword("Double strike")} death={permanent.HasEffectiveKeyword("Deathtouch")}"
                            + $" link={permanent.HasEffectiveKeyword("Lifelink")} vigil={permanent.HasEffectiveKeyword("Vigilance")}"
                            + $" unblockable={CurrentCharacteristics.IsCreature(card) && PrintedModeOutcome.Unblockable(game, permanent)}"
                            + $" shield={permanent.HasRegenerationShield}"
                        : card.Name)
                    .Order(StringComparer.Ordinal)));
        }
        return string.Join("\n", lines);
    }

    private static async Task<(string Before, string After)> Play(string card, int seats, int? mode, CardDefinition? alone,
        ModeDef chosen, string words)
    {
        using var game = Game(seats, card, alone);
        var spell = game.Place(game.Alice, card, ZoneType.Hand);
        game.AddMana(game.Alice, "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}{C}{C}{C}");
        // "target attacking creature" needs an attack on.
        if (chosen.Text.Contains("attacking", StringComparison.OrdinalIgnoreCase))
        {
            using var scope = game.Game.EnterScope();
            LiveAttack.Announce(LiveAttack.Declare(game.Bob, game.Alice,
                [.. game.Bob.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.Name == "Grizzly Bears")]));
        }
        // Only a mode that asks for one has a permanent of two colours to name.
        if (chosen.Text.Contains("multicolored permanent", StringComparison.Ordinal)) game.Place(game.Bob, "Watchwolf");
        if (chosen.Text.StartsWith("Counter target ", StringComparison.Ordinal)) await CastSpellToCounter(game, chosen.Text);
        var before = Snapshot(game, spell);
        if (mode is { } index) game.Script(game.Alice).QueueMode(index);
        // X is announced for the whole spell (CR 601.2b); only a mode that uses it reads it.
        if (spell.ManaCost.Contains("{X}", StringComparison.Ordinal)) game.Script(game.Alice).QueueX(PrintedModeOutcome.AnnouncedX);
        var picks = Picks(game, spell, chosen);
        var chooser = new TargetChooser(game.Alice, spell, SourceIsSpell: true);
        var context = game.Context(game.Alice);
        var printed = PrintedModeOutcome.Of(game, card, words, spell, picks,
            [.. chosen.Targets.SelectMany(spec => Enumerable.Repeat(
                (IReadOnlyList<object>)TargetEvaluator.Candidates(spec, context, chooser).ToList(), Math.Max(1, spec.Min)))]);
        // Each target slot is one answer, however many it takes.
        var taken = 0;
        foreach (var spec in chosen.Targets)
        {
            game.Script(game.Alice).QueueTargets(picks[taken..(taken + Math.Max(1, spec.Min))]);
            taken += Math.Max(1, spec.Min);
        }
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue(
            $"{card}: {chosen.Text} {string.Join("; ", game.Script(game.Alice).ActionsReversed)}");
        printed.Paid();
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        printed.ShouldBe(spell, $"{card} at {seats} seats, {(mode is null ? "the words alone" : "the mode")}");
        return (before, Snapshot(game, spell));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [PlaysEveryMode]
    public async Task EveryModeDoesWhatItsWordsDoAlone(string card)
    {
        var definition = DefinitionOf(card);
        var modes = ((EffectDef.Modal)definition.Faces[0].Spell!.Effect).Modes;
        var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(card)!).Single(line => line.IsModal).Parts
            .Skip(1).Select(part => part.Text["• ".Length..]).ToArray();
        printed.Should().HaveCount(modes.Count);
        foreach (var seats in new[] { 2, 4 })
            for (var i = 0; i < modes.Count; i++)
            {
                var modal = await Play(card, seats, i, null, modes[i], printed[i]);
                var alone = await Play(card, seats, null, Alone(definition, modes[i]), modes[i], printed[i]);

                modal.After.Should().Be(alone.After, $"{card} at {seats} seats: {modes[i].Text}");
                modal.After.Should().NotBe(modal.Before, $"{card} at {seats} seats: {modes[i].Text} does something");
            }
    }

    [Fact]
    public void EveryLineTheFamilyClaimsIsProved()
    {
        var proofs = DeckValidation.DeckValidation.Proofs();
        Family.Claims().Should().NotBeEmpty().And.OnlyContain(claim => proofs[claim.Item1].Any());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AModeWithoutATargetIsNotOffered(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        var spell = game.Place(game.Alice, "Abrade", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse("no mode has a target (CR 700.2a, 601.2c)");

        spell.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.IsEmpty.Should().BeFalse("nothing was paid");
    }
}
