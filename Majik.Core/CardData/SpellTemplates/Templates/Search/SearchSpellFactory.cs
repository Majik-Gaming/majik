using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.SpellTemplates.Templates.Search;

internal static class SearchSpellFactory
{
    /// <summary>Rule 701.20a: the search reveals what it finds when the card says so.</summary>
    internal static string? RevealReason(SpellBindContext ctx) =>
        ctx.RawText.Contains("reveal", StringComparison.OrdinalIgnoreCase) ? ctx.Entity.Name : null;

    /// <summary>
    /// "Search your library for [kind], put it into your hand, then shuffle"
    /// (Diabolic/Demonic-style tutors that deliver to hand).
    /// </summary>
    /// <param name="revealReason">CR 701.18 — when non-null AND a card is
    /// found, publish a <see cref="Majik.Core.Events.CardRevealedEvent"/> for
    /// the picked card so the printed "reveal it" step is observable (Sylvan
    /// Scrying, Eladamri's Call, Steelshaper's Gift, Goblin Matron, …). Pass
    /// the card name. Leave null for tutors that don't reveal (Diabolic Tutor,
    /// Profane Tutor, Wishclaw Talisman).</param>
    internal static SpellDefinition SearchLibrarySpell(
        Player caster, string kindRaw, string? revealReason = null) => new(
        Modes: Array.Empty<string>(), HasVariableX: false,
        TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: p => new IEffect[] { new Effect($"tutor {kindRaw}", async ctx =>
        {
            var you = ctx.YouOf(caster);
            // CR 701.19a — searches consult the agent. The kind predicate
            // pre-filters the candidate list; the agent picks zero or one.
            // Returning null = decline to find (legal under 701.19a).
            bool Pred(ICard c) => kindRaw.ToLowerInvariant() switch
            {
                "basic land" => CurrentCharacteristics.HasType(c, CardType.Land) && CurrentCharacteristics.HasSupertype(c, CardSupertype.Basic),
                "land" => CurrentCharacteristics.HasType(c, CardType.Land),
                "creature" => CurrentCharacteristics.HasType(c, CardType.Creature),
                "artifact" => CurrentCharacteristics.HasType(c, CardType.Artifact),
                "enchantment" => CurrentCharacteristics.HasType(c, CardType.Enchantment),
                "instant" => CurrentCharacteristics.HasType(c, CardType.Instant),
                "sorcery" => CurrentCharacteristics.HasType(c, CardType.Sorcery),
                "planeswalker" => CurrentCharacteristics.HasType(c, CardType.Planeswalker),
                // Empty / "card" = generic tutor — any library card qualifies.
                "" or "card" => true,
                _ => false,
            };
            var generic = kindRaw is "" or "card";
            var rider = new LandSearchRider(Pred, generic ? "card" : $"{kindRaw} card")
            {
                Optional = false, IntoHand = true, Reveal = revealReason is not null,
                HasQuality = !generic, LegacyChoice = Players.Agents.SearchPickPolicy.Qualified, ShuffleReason = $"search/{kindRaw}",
            };
            await rider.SearchAsync(ctx with { Game = ctx.Game ?? BuildPickContext(you, p) },
                you, revealReason ?? kindRaw).ConfigureAwait(false);
        }) });

    internal static SpellDefinition SearchLandToBattlefieldSpell(
        Player caster, string kindRaw, bool tapped) => new(
        Modes: Array.Empty<string>(), HasVariableX: false,
        TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: p => new IEffect[] { new Effect($"tutor land -> battlefield{(tapped ? " tapped" : "")}", async ctx =>
        {
            var you = ctx.YouOf(caster);
            bool Pred(ICard c)
            {
                if (!CurrentCharacteristics.HasType(c, CardType.Land)) return false;
                if (kindRaw.Contains("basic", StringComparison.OrdinalIgnoreCase))
                    return Majik.Core.Cards.BasicLand.Is(c);
                return true;
            }

            var basic = kindRaw.Contains("basic", StringComparison.OrdinalIgnoreCase);
            var rider = new LandSearchRider(Pred, basic ? "basic land card" : "land card")
            {
                Optional = false, EntersTapped = tapped, ShuffleReason = $"search-land/{kindRaw}",
            };
            await rider.SearchAsync(ctx with { Game = ctx.Game ?? BuildPickContext(you, p) }, you, kindRaw)
                .ConfigureAwait(false);
        }) });

    /// <summary>
    /// Green Sun's Zenith template — {X}{G} sorcery (Rule 107.4b X cost).
    /// Tutors the first library card whose color matches <paramref name="colorRaw"/> and
    /// whose mana value ≤ X, placing it directly onto the battlefield (CR 701.19a).
    ///
    /// Color is determined by <see cref="CardColors.GetColors"/>, which derives color
    /// from the card's mana cost pips (CR 105.2a).
    ///
    /// Post-resolution self-return-to-library (the "Shuffle Green Sun's Zenith into
    /// its owner's library" clause, CR 608.2c override) is DEFERRED — v1 lets the
    /// spell go to the graveyard like any other sorcery. Engine infrastructure for
    /// a generic "ShuffleSourceToLibraryOnResolve" hook in SpellCastFlow is needed
    /// to implement it correctly.
    /// </summary>
    internal static SpellDefinition GreenSunsZenithSpell(Player caster, string colorRaw) => new(
        Modes: Array.Empty<string>(), HasVariableX: true,
        TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: p =>
        {
            var x = p.X ?? 0;
            // Map the oracle-text color word to the ManaColor enum value.
            var targetColor = colorRaw.ToLowerInvariant() switch
            {
                "white"  => ManaColor.White,
                "blue"   => ManaColor.Blue,
                "black"  => ManaColor.Black,
                "red"    => ManaColor.Red,
                "green"  => ManaColor.Green,
                _        => ManaColor.Green,
            };
            return new IEffect[] { new Effect($"GSZ x={x}", async ctx =>
            {
                var you = ctx.YouOf(caster);
                var candidates = you.Zones.Library.GetCards()
                    .Where(c =>
                        CurrentCharacteristics.HasType(c, CardType.Creature) &&
                        CardColors.GetColors(c).Contains(targetColor) &&
                        ManaCost.Parse(c.ManaCost).TotalValue <= x)
                    .ToList();

                // CR 701.19a — prompt agent even on zero candidates (see
                // LibrarySearch xmldoc). This is the exact path that
                // silently no-op'd when a user cast GSZ into a deck with
                // no green creatures matching the chosen X.
                var pickCtx = BuildPickContext(you, p);
                var pick = await LibrarySearch.PromptOnlyAsync(
                    ctx.AsYou(you) with { Game = ctx.Game ?? pickCtx },
                    you, candidates,
                    $"{colorRaw} creature card with mana value {x} or less")
                    .ConfigureAwait(false);
                if (pick != null)
                {
                    // CR 603.6a — route through ZoneService so ETB triggers
                    // on the tutored creature fire.
                    var zones = ZoneServiceRegistry.Get(you);
                    if (zones != null)
                    {
                        // #4710 — the awaited move, so a choice made as it
                        // enters is asked.
                        await zones.MoveCardAsync(pick, ZoneType.Library, ZoneType.Battlefield, ctx, you)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        you.Zones.Library.RemoveCard(pick);
                        you.Zones.Battlefield.AddCard(pick);
                        pick.SetZone(ZoneType.Battlefield);
                    }
                }
                // CR 701.20a — shuffle after a search effect, regardless
                // of whether a card was found.
                LibraryShuffle.ShuffleLibrary(you, "green-suns-zenith");

                // "Shuffle this card into its owner's library" (CR 608.2n):
                // the spell leaves the stack for its owner's library, shuffled.
                if ((ctx.Game?.Stack.CurrentlyResolving as Majik.Core.Spells.ISpell)?.Card is Card self)
                    self.MarkShuffleIntoLibraryOnResolution();
            }) };
        });

    /// <summary>
    /// Build a best-effort <see cref="GameContext"/> for a tutor closure so
    /// the agent's <c>ChooseLibraryPickAsync</c> can see opponent board
    /// state. The closure model is sync-over-async — at execution time we
    /// only have <see cref="ChosenSpellParams.AllPlayers"/> from the cast
    /// flow plus the caster; we don't have the live priority window, turn
    /// number, phase, or stack reference. Fill those with neutral
    /// placeholders (caster as active player, fresh empty stack, no phase)
    /// — <see cref="Majik.Bot.Heuristic.LibraryPickPolicy"/> only consumes
    /// <c>AllPlayers</c>, so the placeholders are inert in v2. Returns null
    /// when the roster is unavailable so the policy falls back to its
    /// pre-ctx neutral defaults instead of seeing a single-player game.
    /// </summary>
    private static GameContext? BuildPickContext(Player caster, ChosenSpellParams p)
    {
        if (p.AllPlayers is null || p.AllPlayers.Count == 0) return null;
        return new GameContext(
            self: caster,
            allPlayers: p.AllPlayers,
            activePlayer: caster,
            turnNumber: 0,
            currentPhase: null,
            stack: new Majik.Core.Stack.Stack());
    }
}
