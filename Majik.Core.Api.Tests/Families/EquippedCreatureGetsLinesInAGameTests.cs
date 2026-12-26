using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5907 — the family of the printed line that is wholly "Equipped creature gets +N/+M." (CR 301.5, 611.3a, 613.4c).
/// Every card with a factory or a definition that prints the line is played in real games: beside two 3/5s and an opponent's, the
/// Equipment gives nothing until it is attached; attached, the creature it is on gets exactly the printed change and
/// no other creature does; attached again to the second creature, the first is back at 3/5 and the second has the
/// change (CR 301.5c); when the Equipment leaves, the change ends at once (CR 611.3b). The scenarios seat the same
/// game three other ways: the controller does not own the Equipment (CR 108.3, 110.2), three players with the
/// controller third and on another's turn (CR 102.3), and a token copy, which enters unattached and gives nothing
/// until it is equipped itself (CR 707.2, 400.7). The citation is <c>family:equipped-creature-gets(+2/+0)</c>.
/// <para>Plain and Copy attach through the card's own equip ability, paid in the controller's main phase. ThreeSeats
/// attaches with <see cref="Permanent.AttachTo"/> (CR 701.3a): there it is not the controller's turn, so equip's
/// sorcery timing cannot be met (CR 702.6a). ControlChange does too: activation by a controller who does not own the
/// Equipment is the equip family's open gap (#5026), and the static names no player.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(EquippedCreatureGetsFamily), "row:2a4e679deb90")]
[PlaysFamily("equipped-creature-gets")]
public sealed class EquippedCreatureGetsLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open
    /// item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("equipped-creature-gets");

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Variant.Plain));

    /// <summary>A card with a factory or a definition (a generated one carries the static ability, majik#5915) has
    /// the ability; a card built from its text alone has none, and no equip ability, so its line is not read for it
    /// here and no family plays or claims it on this line's account.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) => EmbeddedCardRepository.HasFactory(card.Name);

    /// <summary>The creature the Equipment goes on: a 3/5.</summary>
    internal const string Host = "Siege Mastodon";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryLine_GivesTheEquippedCreatureExactlyItsChange(string name) => Play(name, Variant.Plain);

    /// <summary>The per-card game, seated as <paramref name="variant"/> says.</summary>
    internal static async Task Play(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        var (power, toughness) = Change(line.Parameters);

        using var game = Table.New(variant);
        var table = Table.Of(game);
        var before = Snapshot.Of(game);

        var card = variant == Variant.Copy ? await CopyOfAnEquippedOriginal(game, table, name, power, toughness) : table.Arrive(name);
        var first = (Permanent)game.Place(table.You, Host);
        var second = (Permanent)game.Place(table.You, Host);
        var theirs = (Permanent)game.Place(table.Foe, Host);
        // What the Equipment's entry triggered is its other lines' proof.
        await game.ResolveAsync();

        card.Controller.Should().Be(table.You);
        Stats(first, 3, 5, "nothing is equipped yet (CR 301.5)");
        Stats(second, 3, 5, "nothing is equipped yet (CR 301.5)");

        await Attach(game, table, card, first);
        Stats(first, 3 + power, 5 + toughness, $"{name} gives the creature it equips {line.Parameters} (CR 613.4c)");
        Stats(second, 3, 5, "only the equipped creature (CR 301.5c)");
        Stats(theirs, 3, 5, "only the equipped creature");

        await Attach(game, table, card, second);
        Stats(first, 3, 5, "the change follows the host: the old one is at its own power and toughness (CR 301.5c, 611.3a)");
        Stats(second, 3 + power, 5 + toughness, "and the new host has it");

        ScenarioKit.Leave(game, card);
        Stats(second, 3, 5, "the static ability ends with the Equipment (CR 611.3b)");
        Stats(first, 3, 5, "and nothing is left of it");

        // At three seats a two-player line touches no third seat.
        foreach (var seat in table.Bystanders)
        {
            var index = game.Players.ToList().IndexOf(seat);
            ScenarioKit.Unchanged(before, Snapshot.Of(game), index);
        }
    }

    /// <summary>Plain and Copy: the card's own equip ability, paid, resolved. Otherwise the attach alone (CR 701.3a).</summary>
    internal static async Task Attach(TestGame game, Table table, Permanent card, Permanent host)
    {
        if (table.Variant is Variant.Plain or Variant.Copy)
        {
            var equip = card.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle($"{card.Name} has one equip ability").Subject;
            KeywordLines.Give(game, table.You, equip.EquipCost.ToString());
            (await game.ActivateAsync(table.You, equip, host)).Should().BeTrue($"{card.Name} is equipped in its controller's main phase (CR 702.6a)");
            await game.ResolveAsync();
        }
        else
        {
            using var scope = game.Game.EnterScope();
            card.AttachTo(host);
        }
        game.CheckStateBasedActions();
        card.AttachedTo.Should().BeSameAs(host, $"{card.Name} is attached to {host.Name} (CR 301.5)");
    }

    /// <summary>The original is on its owner's creature and working; the token copy made of it for "you" enters
    /// unattached and gives nothing, and the original leaves (CR 707.2, 400.7).</summary>
    internal static async Task<Permanent> CopyOfAnEquippedOriginal(TestGame game, Table table, string name, int power, int toughness)
    {
        var owners = (Permanent)game.Place(table.Owner, Host);
        var original = table.Stage(name);
        using (game.Game.EnterScope()) original.AttachTo(owners);
        var triggers = game.Services.Triggers;
        var mark = triggers.PendingCount;
        var copy = TokenFactory.CreateCopies(original, table.You, 1, game.Services.Zones).Single();
        triggers.Withdraw(triggers.QueuedSince(mark));
        await game.ResolveAsync();

        copy.AttachedTo.Should().BeNull("a copy enters unattached: attachment is not copiable (CR 707.2)");
        Stats(owners, 3 + power, 5 + toughness, "the original still works on its own creature");
        ScenarioKit.Leave(game, original, ZoneType.Exile);
        Stats(owners, 3, 5, "the copy gives the creature the original was on nothing (CR 400.7)");
        return copy;
    }

    internal static (int Power, int Toughness) Change(string parameters)
    {
        var parts = parameters.Split('/');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    internal static void Stats(Permanent creature, int power, int toughness, string because) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness()).Should().Be((power, toughness), because);
}
