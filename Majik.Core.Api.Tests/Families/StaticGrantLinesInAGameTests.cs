using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card games of <see cref="StaticGrantFamily"/>: every card with a definition whose line the family reads gives a
/// permanent of the group that you control the quoted trigger, which does what is printed for its controller, and no other
/// player's permanent has it. The card leaving takes the trigger away (CR 611.3a). The scenarios seat the same game with a
/// controller who does not own the card, at three seats, and with a token copy.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(StaticGrantFamily.FamilyName)]
public sealed class StaticGrantLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(StaticGrantFamily.FamilyName);

    /// <summary>A card built from its text alone has no static ability of this line, so it is neither played nor claimed.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryLine_GivesTheGroupItsQuotedTrigger(string name) => Play(name, Variant.Plain);

    internal static async Task Play(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name))
        {
            var parts = StaticGrantFamily.Parse(line.Parameters)!;
            var quote = parts.Quote;
            var yoursOnly = parts.Subject.EndsWith("you control", StringComparison.Ordinal);
            using var game = Table.New(variant);
            var table = Table.Of(game);
            for (var i = 0; i < 4; i++) game.Place(table.You, "Forest", ZoneType.Library);
            // A vanilla artifact creature that is a Sliver is in every group these lines name.
            var mine = (Permanent)game.Place(table.You, "Metallic Sliver");
            var theirs = (Permanent)game.Place(table.Foe, "Metallic Sliver");
            var card = table.Arrive(name);
            game.CheckStateBasedActions();

            mine.Abilities.OfType<ITriggeredAbility>().Should().ContainSingle($"{name}: the group has the trigger");
            theirs.Abilities.OfType<ITriggeredAbility>().Should().HaveCount(yoursOnly ? 0 : 1,
                $"{name}: another player's permanent has the trigger only when the group is not yours alone");

            if (IsAttackFight(quote)) await AttacksAndFights(game, table.You, table.Foe, mine, card, name);
            else await ConnectsAndDoesAsPrinted(game, table.You, table.Foe, mine, quote, name);

            game.Leave(card, ZoneType.Graveyard);
            game.CheckStateBasedActions();
            mine.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty($"{name}: the grant ends with its source (CR 611.3a)");
        }
    }

    internal static bool IsAttackFight(string quote) =>
        quote.StartsWith("Whenever this creature attacks, you may have it fight ", StringComparison.Ordinal);

    // The bearer attacks, its controller takes the offer, and it and the granter deal each other damage (CR 701.14a).
    internal static async Task AttacksAndFights(TestGame game, Core.Players.Player you, Core.Players.Player foe,
        Permanent bearer, Permanent granter, string name)
    {
        var (dealt, taken) = (bearer.GetEffectivePower(), granter.GetEffectivePower());
        var damage = granter.MarkedDamage;
        game.Script(you).QueueYesNo(true);
        game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)bearer, foe));
        await game.ResolveAsync();

        granter.MarkedDamage.Should().Be(damage + dealt, $"{name}: the bearer deals its power to the granter");
        taken.Should().BeGreaterThan(bearer.GetEffectiveToughness());
        bearer.Zone.Should().Be(ZoneType.Graveyard, $"{name}: the granter deals its power to the bearer");
    }

    // Combat damage to a player, then what the printed quote says happens for the bearer's controller.
    internal static async Task ConnectsAndDoesAsPrinted(TestGame game, Core.Players.Player you, Core.Players.Player foe,
        Permanent bearer, string quote, string name)
    {
        var hand = you.Zones.Hand.Count;
        var library = you.Zones.Library.Count;
        var counters = bearer.Counters.Count(CounterType.PlusOnePlusOne);
        DamageFunnel.Deal(foe, 1, bearer, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();

        if (quote.EndsWith("draw a card.", StringComparison.Ordinal))
            (you.Zones.Hand.Count - hand).Should().Be(1, $"{name}: the bearer's controller draws");
        else if (quote.Contains("+1/+1 counter", StringComparison.Ordinal))
            bearer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters + 1, $"{name}: the bearer gets the counter");
        else if (quote.Contains("exile the top card of your library", StringComparison.Ordinal))
            (library - you.Zones.Library.Count).Should().Be(1, $"{name}: the top card is exiled");
        else throw new NotSupportedException($"{name}: a quote these games do not know: {quote}");
    }
}
