using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Stack;

/// <summary>
/// CR 601.2a — a spell whose card has moved to the stack but whose casting is
/// not finished: its caster is still choosing modes, X, targets or paying
/// costs (CR 601.2b–h), and the <see cref="Majik.Core.Spells.Spell"/> object
/// is not pushed yet. State snapshots and an explicit read of the spell's
/// announced characteristics can see it. <see cref="Stack.GetAll"/> and
/// triggers see the spell object only after the cast completes.
/// <see cref="Id"/> is the id the spell gets once it is pushed.
/// </summary>
public sealed class CastInProgress
{
    internal CastInProgress(ICard card, Player caster, Guid id, IAlternativeCost? alternative)
    {
        Alternative = alternative;
        Card = card;
        Caster = caster;
        Id = id;
        From = card.Zone;
        FromPrivateLook = IsPrivateLibraryProposal(card);
    }

    public ICard Card { get; }
    public Player Caster { get; }
    public Guid Id { get; }

    /// <summary>CR 601.2a. The zone the card is cast from. Some proposals leave it there until the cast is finished.</summary>
    internal ZoneType From { get; }

    internal CastReveal? Reveal { get; private set; }
    internal bool FromPrivateLook { get; }

    // CR 401.2, 701.20e. A modal back face stands in for the card with the reveal grants.
    internal static bool IsPrivateLibraryProposal(ICard card)
    {
        if (card is not Card { Zone: ZoneType.Library } concrete
            || (concrete.BackFaceOf ?? concrete).Reveals is not { } grants) return false;
        lock (grants)
        {
            var looked = false;
            foreach (var grant in grants)
            {
                if (!grant.Live(card)) continue;
                if (grant.Viewers is null) return false;
                looked = true;
            }
            return looked;
        }
    }

    internal CastReveal RevealIdentity() => Reveal ??= new();

    /// <summary>The alternative cost or permission the spell is cast with (CR 601.2b), if any.</summary>
    public IAlternativeCost? Alternative { get; }

    /// <summary>The additional costs announced so far (CR 601.2b), when X is chosen: they
    /// can raise the total, lower it, or tap a creature that then makes no mana.</summary>
    public IReadOnlyList<IAdditionalCost> Additional { get; internal set; } = [];

    internal Game.SpellDefinition? Definition { get; set; }
    internal IReadOnlyList<int> Modes { get; set; } = [];
    internal int? FixedX { get; set; }
    /// <summary>CR 601.2e. The selected graveyard permission can limit the X the caster may announce.</summary>
    internal GraveyardCastAlternativeCost? GraveyardTerms { get; set; }

    /// <summary>The current mana value after choices are announced (CR 601.2b, 202.3e, 903.3e).</summary>
    internal int? AnnouncedManaValue { get; set; }

    /// <summary>Target slots chosen so far (CR 601.2c), in announcement order.</summary>
    public IReadOnlyList<IReadOnlyList<object>> Targets { get; internal set; } = Array.Empty<IReadOnlyList<object>>();
}

// An immutable identity for this cast occurrence, including retries that reuse a stack ID.
internal sealed class CastReveal;
