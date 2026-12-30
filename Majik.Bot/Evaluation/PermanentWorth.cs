using System.Collections.Frozen;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Bot.Evaluation;

/// <summary>
/// The bot's one valuation of what a permanent does beyond its power and toughness, read from the
/// abilities its card has. In cards: a permanent that does something is worth at least the card it
/// was in hand, so playing it is never worse than keeping it.
/// </summary>
internal static class PermanentWorth
{
    /// <summary>A card's worth in the power-and-toughness points that combat and targeting count.</summary>
    internal const double PointsPerCard = 2;

    private const double DoesSomething = 1;

    private const double WantedMana = 1;

    private const double MoreThanAKeyword = 0.5;

    private const double PerSharedKeyword = 0.125;

    /// <summary>The most <see cref="Of"/> gives.</summary>
    internal const double Most = DoesSomething + MoreThanAKeyword + WantedMana;

    // Keywords that only change how the spell is cast (CR 702): nothing once it is on the battlefield.
    private static readonly FrozenSet<string> CastingOnly = FrozenSet.ToFrozenSet(
        ["Affinity", "Convoke", "Delve", "Flash", "Kicker", "Partner"], StringComparer.OrdinalIgnoreCase);

    /// <summary>What <paramref name="card"/> does, in cards. 0 for a land (the mana-source term
    /// counts it), for a card that is not a permanent or has no abilities (an enters ability of a
    /// permanent already on the battlefield is spent), and for one that would
    /// not stay: toughness 0 or less (CR 704.5f) or a second legendary permanent (CR 704.5j).
    /// <paramref name="viewer"/> is the seat asking: it learns what a hand holds only where it may
    /// look (CR 402.3). With none, only public cards count.</summary>
    public static double Of(ICard card, Player? viewer)
    {
        if (card is not Permanent || card is Land) return 0;
        if (card is Creature { Toughness: <= 0 } && !((card.Controller ?? card.Owner) is { } enters
            && Majik.Core.Players.Agents.EntrySizePolicy.SizeAsItEnters(card, enters) is { Toughness: > 0 })) return 0;
        if (CopiesAnExiledCard(card)) return 0;

        var does = false;
        var mana = false;
        var more = false;
        var sharing = 0.0;
        var controller = card.Controller ?? card.Owner;
        var entered = card.IsPresentOnBattlefield;
        foreach (var ability in card.Abilities)
        {
            if (entered && ability is ITriggeredAbility { Condition.FiresOnlyOnOwnEntry: true }) continue;
            // One that only sacrifices the permanent is its price, not something it does (CR 701.21a).
            if (ability is TriggeredAbility { DefinedEffect: EffectDef.SacrificeSource }) continue;
            if (ability is KeywordAbility keyword)
            {
                does |= !CastingOnly.Contains(keyword.Keyword);
                continue;
            }
            if (ability is TriggeredAbility { DefinedEffect: EffectDef.ShareKeywords { Recipients: Affected.Each } share }
                && controller is not null)
            {
                sharing = Math.Max(sharing, Math.Min(MoreThanAKeyword, PerSharedKeyword * share.PotentialGroupGrants(controller)));
                continue;
            }
            does = true;
            if (ability is IManaAbility) mana = true;
            else more = true;
        }
        if (!does && sharing == 0) return 0;
        if (controller is not null && Majik.Core.Players.Agents.LegendRulePolicy.WouldBeASecond(card, controller)) return 0;

        return DoesSomething
            + (more ? MoreThanAKeyword : sharing)
            + (mana && controller is not null && WantsMana(controller, card, viewer) ? WantedMana : 0);
    }

    /// <summary>A creature's size and what it does, in power-and-toughness points.
    /// <paramref name="scale"/> is <see cref="ArchetypeWeights.Abilities"/>. Combat asks for no
    /// seat, so no hand counts.</summary>
    public static double Points(Permanent creature, double scale = 1)
        => creature.GetEffectivePower() + creature.GetEffectiveToughness() + scale * PointsPerCard * Of(creature, viewer: null);

    internal static double CombatLoss(Permanent creature, double scale) =>
        Points(creature, scale) - Majik.Core.Players.Agents.TokenTriggerValue.DeathBatchPoints(creature);

    /// <summary>The worth of everything <paramref name="player"/> has on the battlefield, in cards.</summary>
    public static double OnBattlefield(Player player, Player viewer)
    {
        var total = 0.0;
        foreach (var card in player.Zones.Battlefield.CardsView)
            total += Of(card, viewer);
        return total;
    }

    // The engine runs such a copy's effects with no cast, target or player (CR 707.12, board item
    // 348739922), so it mostly does nothing and imprinting only loses the card. Remove with the item.
    private static bool CopiesAnExiledCard(ICard card)
        => card.Abilities.OfType<ActivatedAbility>().Any(a => a.Effects.Any(
            e => e.Description?.Contains("copy the exiled card", StringComparison.OrdinalIgnoreCase) == true));

    // Mana is wanted while something the player is seen to hold costs more than their sources give.
    private static bool WantsMana(Player player, ICard source, Player? viewer)
    {
        var sources = 0;
        foreach (var card in player.Zones.Battlefield.CardsView)
        {
            if (!ReferenceEquals(card, source) && (card is Land || card.Abilities.OfType<IManaAbility>().Any()))
                sources++;
        }
        if (viewer is not null)
        {
            foreach (var held in player.Zones.Hand.CardsView)
            {
                if (SeatCardView.Of(viewer, held).TryGetFace(out _) && Costs(held)) return true;
            }
        }
        return player.Zones.Command.CardsView.Any(Costs);

        bool Costs(ICard c)
            => !ReferenceEquals(c, source) && c is not Land
                && ManaCost.Parse(c.ManaCost ?? string.Empty).CheapestTotal > sources;
    }
}
