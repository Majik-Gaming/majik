using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Narset, Parter of Veils ({1}{U}{U}), legendary planeswalker with five starting loyalty.
/// The shared draw limit applies to her current controller's opponents (CR 121.2b).
/// Her −2 looks at the top four cards, may reveal and keep a noncreature, nonland card,
/// and puts the rest on the bottom in random order.
/// </summary>
[CardName("Narset, Parter of Veils")]
public static class NarsetParterOfVeilsFactory
{
    public const string CardName = "Narset, Parter of Veils";
    public const string PrintedManaCost = "{1}{U}{U}";
    public const int StartingLoyalty = 5;
    public const int LookCount = 4;

    /// <summary>
    /// Construct Narset, Parter of Veils with no resolvers wired. Shape /
    /// dispatcher posture — the printed static and -2 body silently
    /// skip; loyalty change still applies (CR 606.3).
    /// </summary>
    public static Planeswalker Create(Player owner) =>
        Create(owner, opponentResolver: null, eventBus: null);

    /// <summary>
    /// Construct Narset, Parter of Veils with the printed-static
    /// lifecycle wired against <paramref name="eventBus"/> and per-
    /// opponent <see cref="ReplacementBus"/> registration via
    /// <paramref name="opponentResolver"/>.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="opponentResolver">Returns the set of players treated
    /// as opponents at restriction-sync time. Each opponent must have a
    /// non-null <see cref="Player.Replacements"/> bus for the restriction
    /// to take effect; opponents without a bus are silently skipped.
    /// Called when Narset enters the battlefield. May be null —
    /// restriction simply won't activate.</param>
    /// <param name="eventBus">Event bus for ETB/LTB tracking of the
    /// printed static. May be null to check only the initial zone.</param>
    public static Planeswalker Create(
        Player owner,
        Func<IReadOnlyList<Player>>? opponentResolver,
        IEventBus? eventBus)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var narset = new Planeswalker(
            name: CardName,
            manaCost: PrintedManaCost,
            startingLoyalty: StartingLoyalty,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Narset });

        narset.SetOwner(owner);
        narset.SetController(owner);

        // -- Printed static (CR 117.1a) — "Each opponent can't draw more
        //    than one card each turn." -----------------------------------
        if (opponentResolver is not null)
            DrawLimitReplacement.Attach(narset, opponentResolver, eventBus, maximum: 1, opponentsOnly: true);

        // -- -2: peek top 4, agent picks WHICH noncreature/nonland to
        //        reveal + put into hand, rest to bottom in random order. ---
        narset.AddAbility(new LoyaltyAbility(narset, -2, new[]
        {
            Fx.Inline("Narset, Parter of Veils -2", ctx => ResolveMinus2Async(owner, ctx)),
        }));

        return narset;
    }

    /// <summary>
    /// CR 116.x / CR 701.19 — resolve the -2: look at the top four cards,
    /// the agent MAY reveal a noncreature/nonland card from among them and
    /// put it into hand, then put the rest on the bottom of the library in a
    /// random order.
    /// <para>
    /// The pick is agent-driven via
    /// <see cref="IPlayerAgent.ChooseFromRevealedAsync"/> (the shared
    /// reveal-and-choose surface): the agent receives the FULL peek (so a
    /// remote UI can render every revealed card — CR 701.15) plus the
    /// eligible noncreature/nonland subset, and chooses WHICH card to reveal
    /// (or declines — revealing is a "may"). Falls back to the deterministic
    /// first-eligible pick when no agent is registered (shape / dispatcher-
    /// test posture). The remainder is shuffled (CR 701.19 — "random order")
    /// before being placed on the bottom of the library.
    /// </para>
    /// </summary>
    private static async ValueTask ResolveMinus2Async(Player owner, ResolutionContext ctx)
    {
        // Snapshot the top N (or fewer if the library is smaller).
        var top = owner.Zones.Library.GetCards().Take(LookCount).ToList();
        if (top.Count == 0) return;

        var eligible = top.Where(IsEligibleReveal).ToList();

        // "You may reveal a noncreature, nonland card … and put it into your
        // hand." CR 116.x — agent-driven WHICH-card pick over the eligible
        // subset; optional (the "may"). Deterministic first-eligible fallback
        // when no agent is registered.
        ICard? picked;
        if (ctx.Decisions.IsSeated(owner))
        {
            picked = await ctx.Decisions
                .FromRevealedAsync(
                    owner,
                    ctx.Game,
                    revealed: top,
                    eligible: eligible,
                    optional: true,
                    label: "Narset, Parter of Veils: reveal a noncreature, nonland card to put into your hand",
                    ct: ctx.Ct)
                .ConfigureAwait(false);
        }
        else
        {
            picked = eligible.Count > 0 ? eligible[0] : null;
        }

        if (picked != null)
        {
            // CR 701.16 — the elected "you may reveal a noncreature, nonland
            // card …" becomes public. Publish the reveal while the card is
            // still in the library (mirroring the printed "reveal … and put it
            // into your hand" order) via the shared EventBusRegistry seam, so
            // opponents/observers + the portal's reveal-flash see it.
            // Best-effort: no-op when no bus is registered. Declining the "may"
            // (picked == null) publishes nothing — a peek that ends private.
            LibrarySearch.PublishRevealIfRequested(owner, picked, CardName);

            owner.Zones.Library.RemoveCard(picked);
            owner.Zones.Hand.AddCard(picked);
            picked.SetZone(ZoneType.Hand);
            top.Remove(picked);
        }

        // "Put the rest on the bottom of your library in a random order."
        // CR 701.19 — shuffle the remainder, then move each to the bottom in
        // that order.
        if (top.Count > 0)
        {
            var rng = GameRandomRegistry.Get(owner);
            rng.Shuffle(top);
            foreach (var c in top)
            {
                owner.Zones.Library.RemoveCard(c);
                owner.Zones.Library.AddCard(c); // AddCard appends to bottom
            }
        }
    }

    private static bool IsEligibleReveal(ICard c)
    {
        // "Noncreature, nonland" — exclude both card types regardless of
        // any other type (e.g. an artifact-creature is excluded by the
        // creature half).
        if (c.HasType(CardType.Creature)) return false;
        if (c.HasType(CardType.Land)) return false;
        return true;
    }
}
