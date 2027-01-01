using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Primitives;

namespace Majik.Core.Tokens;

/// <summary>
/// CR 111 — builds token creatures on the battlefield. The returned card
/// is marked <see cref="Permanent.IsToken"/> so SBA 704.5d removes it from
/// any zone other than the battlefield.
/// </summary>
public static class TokenFactory
{
    /// <summary>
    /// CR 111.4 — the name of a token whose maker states none: its subtypes plus
    /// "Token" ("Human Soldier Token"). The one place that rule is written; every
    /// token's maker leaves the name out unless the card prints one.
    /// </summary>
    public static string UnstatedName(IEnumerable<CardSubtype> subtypes) =>
        string.Join(' ', subtypes.Select(SubtypeNames.Printed).Append("Token"));

    /// <summary>
    /// Token characteristics shape. CR 111.4 — the effect that creates a
    /// token enumerates its P/T, subtypes, colour, and any granted
    /// keyword abilities, and its name only when it states one. Token colour is carried explicitly (not derived
    /// from a printed mana cost — tokens have none) and stamped on the
    /// resulting <see cref="Card.TokenColorsOverride"/> so
    /// <see cref="CardColors.GetColors"/> returns the correct colour set
    /// for protection / lord-style pumps / colour-matters triggers
    /// (CR 105 / CR 903.4).
    /// </summary>
    /// <param name="Colors">Explicit colour set. <c>null</c> defaults to
    /// "colourless" (an empty override is stamped so the token reports
    /// no colours regardless of any future cost-derived inference).
    /// Single-colour tokens pass a one-element list (<c>[ManaColor.White]</c>
    /// for Ocelot Pride's Cats); multi-colour tokens pass each colour
    /// (<c>[ManaColor.Blue, ManaColor.Red]</c> for Stormchaser's Talent's
    /// Mercenary).</param>
    /// <param name="Named">The name the maker states ("named Ragavan"), or the
    /// name a copy takes from what it copies (CR 707.2); null when it states
    /// none, and <see cref="Name"/> is then derived (CR 111.4).</param>
    public record TokenSpec(
        int Power,
        int Toughness,
        IReadOnlyList<CardSubtype>? Subtypes = null,
        IReadOnlyList<string>? Keywords = null,
        IReadOnlyList<ManaColor>? Colors = null,
        // CR 111.4 / 604.3 — "with 'This token's power and toughness are each
        // equal to …'", and a copy of an object that has such an ability.
        CharacteristicPowerToughness? DefinedPowerToughness = null,
        // CR 111.4 / 613.4c — "with 'This token gets +N/+N …'", and a copy of
        // an object that has such an ability.
        PowerToughnessModifier? OwnModifier = null,
        // CR 111.4 — the card types the token has beside creature ("artifact
        // creature token").
        IReadOnlyList<CardType>? ExtraTypes = null,
        // CR 111.4 — the abilities the token is created with that are not
        // keywords ("with 'Sacrifice this token: Add {C}.'"), built for each
        // token made, so a doubled token and a copy of the token have them too.
        Func<Permanent, Player, IEnumerable<IAbility>>? Abilities = null,
        // CR 111.4, 205.4 — "legendary" and the other supertypes.
        IReadOnlyList<CardSupertype>? Supertypes = null,
        string? Named = null)
    {
        internal virtual PredefinedToken? Predefined => null;
        internal virtual bool IsCreature => true;

        internal bool HasType(CardType type) => Predefined is { } predefined ? predefined.Type == type
            : type == CardType.Creature ? IsCreature : ExtraTypes?.Contains(type) == true;

        /// <summary>The token object's name (CR 111.4).</summary>
        public string Name => Named ?? UnstatedName(Subtypes ?? []);
    }

    /// <summary>Create a creature token and put it onto the battlefield under
    /// the given controller. Uses <see cref="ZoneService"/> when supplied so
    /// CardMovedEvent fires (triggers Soul Warden etc.). The token's colour
    /// identity (CR 105 / CR 111.4) is stamped from
    /// <see cref="TokenSpec.Colors"/>; callers should pass the printed
    /// colour explicitly, including an empty list for colourless tokens
    /// (Wurmcoil's Wurms, Karn Scion's Constructs).
    /// <para>#4006 — the creation is a <see cref="TokenCreationIntent"/> on the
    /// controller's replacement bus, as every token creation is (CR 111.1,
    /// 614.1a): Parallel Lives or Doubling Season on the battlefield makes
    /// more. The first token made is returned; the others enter beside it. A
    /// replacement that would make none is not honoured by this overload (its
    /// callers need the token); use the counted overload for that.</para></summary>
    public static Creature CreateOnBattlefield(
        TokenSpec spec,
        Player controller,
        ZoneService? zones = null,
        bool entersTapped = false)
    {
        if (spec == null) throw new ArgumentNullException(nameof(spec));
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        if (controller.Replacements is { } bus
            && bus.Apply(new TokenCreationIntent(controller, spec, 1) { EntersTapped = entersTapped })
                is { TotalCount: > 0 } adjusted)
        {
            if (adjusted is { PartCount: 1, Count: 1, Spec.Predefined: null })
                return Mint(adjusted.Spec, adjusted.Controller, zones, adjusted.EntersTapped);
            return MintCreatures(adjusted, zones)[0];
        }
        return Mint(spec, controller, zones, entersTapped);
    }

    private static Creature Mint(
        TokenSpec spec, Player controller, ZoneService? zones, bool entersTapped = false)
    {
        var token = BuildToken(spec, controller);
        ZoneService.PutNewObjectOntoBattlefield(token, controller, zones, entersTapped: entersTapped);
        return token;
    }

    internal readonly record struct TokenEntrant(Permanent Card, ObjectRef Object);

    internal static About AboutEntrants(IReadOnlyList<TokenEntrant> entrants) =>
        About.Objects(entrants.Select(static entry => new TriggeringObject(entry.Card, entry.Object)));

    internal readonly record struct TokenBatchResult(IReadOnlyList<TokenEntrant> Entrants);

    internal static ValueTask<TokenBatchResult> CreateEntrantsAsync(
        TokenSpec spec, Player controller, ResolutionContext ctx) => CreateEntrantsAsync(spec, controller, 1, ctx);

    // CR 111.1, 400.7. These are the tokens that entered in this instruction, with
    // their battlefield identities even if a notification has since moved them.
    internal static async ValueTask<TokenBatchResult> CreateEntrantsAsync(
        TokenSpec spec, Player controller, int count, ResolutionContext ctx, bool entersTapped = false)
    {
        List<TokenEntrant>? entrants = null;
        await CreateOnBattlefieldAsync(spec, controller, count, ctx, entersTapped,
            (card, entered) => (entrants ??= []).Add(new TokenEntrant(card, entered))).ConfigureAwait(false);
        return new(entrants ?? (IReadOnlyList<TokenEntrant>)Array.Empty<TokenEntrant>());
    }

    internal static ValueTask CreateOnBattlefieldAsync(TokenSpec spec, Player controller, ResolutionContext ctx) =>
        CreateOnBattlefieldAsync(spec, controller, 1, ctx);

    /// <summary>"Create N [tokens]": they enter at one time (CR 701.7a).</summary>
    internal static ValueTask CreateOnBattlefieldAsync(
        TokenSpec spec, Player controller, int count, ResolutionContext ctx, bool entersTapped = false,
        ZoneService? fallback = null) =>
        CreateOnBattlefieldAsync(spec, controller, count, ctx, entersTapped, onCommittedEntry: null, fallback);

    /// <summary>One awaited batch of ordinary predefined tokens (CR 111.10, 614.16, 616.1).</summary>
    internal static ValueTask CreatePredefinedAsync(
        PredefinedToken token, Player controller, int count, ResolutionContext ctx, bool entersTapped, ZoneService? fallback = null,
        int plusOneCounters = 0, Permanent? attachedTo = null, Action<Permanent, ObjectRef>? onCommittedEntry = null) =>
        CreateOnBattlefieldAsync(PredefinedSpec(token), controller, count, ctx, entersTapped, onCommittedEntry, fallback,
            plusOneCounters, token.IsAura ? AuraEntry.AttachedTo(attachedTo) : null);

    /// <summary>CR 303.4i, 701.7a: each legal host gets a part of one creation batch. A replacement can change its
    /// quantity without changing which object that part's tokens enchant.</summary>
    internal static ValueTask CreateRolesAsync(PredefinedToken role, Player controller, IReadOnlyList<Permanent> hosts,
        ResolutionContext ctx)
    {
        if (controller.HasLost || hosts.Count == 0) return ValueTask.CompletedTask;
        var aura = BuildRole(role, controller);
        var enchant = CardData.AuraEnchant.Printed(aura);
        var source = new Rules.ProtectionQuality.Entering(aura, controller, null);
        var parts = ImmutableArray.CreateBuilder<TokenCreationPart>(hosts.Count);
        foreach (var host in hosts)
            if (CardData.AuraEnchant.Allows(aura, enchant, host, controller, source, entering: true))
                parts.Add(new(new PredefinedTokenSpec(role) { Attachment = AuraEntry.AttachedTo(host) }, 1));
        return CreateTogetherAsync(controller, parts.ToImmutable(), ctx, attachRoles: true);
    }

    private static async ValueTask CreateOnBattlefieldAsync(
        TokenSpec spec, Player controller, int count, ResolutionContext ctx, bool entersTapped,
        Action<Permanent, ObjectRef>? onCommittedEntry, ZoneService? fallback = null,
        int plusOneCounters = 0, AuraEntry? auraEntry = null)
    {
        // CR 614.7, 800.4a: there is no creation of zero tokens or for a player who has left.
        if (count <= 0 || controller.HasLost) return;
        // A contribution returns after preparation, before its enclosing batch can commit.
        if (onCommittedEntry is not null
            && (ResolvingGame.Zones(ctx, fallback) ?? ZoneServiceRegistry.Get(controller))?.IsMovingSimultaneously == true)
            throw new InvalidOperationException("Token entry receipts require an independently awaited entry batch.");
        if (await PrepareCreationAsync(new(controller, spec, count) { EntersTapped = entersTapped }, ctx).ConfigureAwait(false) is not { } intent) return;
        await EnterCreationAsync(intent, ctx, fallback, plusOneCounters, auraEntry, onCommittedEntry).ConfigureAwait(false);
    }

    // CR 101.4, 614.16. Each player has a creation intent; all surviving entrants share one awaited move.
    internal static ValueTask CreateForPlayersAsync(TokenSpec spec, Player controller, int count, ResolutionContext ctx) =>
        count <= 0 ? ValueTask.CompletedTask : CreateForPlayersAsync(spec,
            EachPlayer.Of(ctx, [controller]).Select(player => (player, count)), ctx, onCommittedEntry: null);

    internal static async ValueTask<TokenBatchResult> CreateForPlayersAsync(TokenSpec spec,
        IReadOnlyDictionary<Player, int> counts, ResolutionContext ctx)
    {
        List<TokenEntrant>? entrants = null;
        var players = EachPlayer.Of(ctx, ctx.Game is null ? [.. counts.Keys] : null);
        await CreateForPlayersAsync(spec, players.Select(player => (player, counts.GetValueOrDefault(player))), ctx,
            (card, entered) => (entrants ??= []).Add(new TokenEntrant(card, entered))).ConfigureAwait(false);
        return new(entrants ?? (IReadOnlyList<TokenEntrant>)Array.Empty<TokenEntrant>());
    }

    internal static ValueTask CreateForPlayersAsync(TokenSpec spec, IEnumerable<Player> creators, int count,
        ResolutionContext ctx) =>
        CreateForPlayersAsync(spec, creators.Select(player => (player, count)), ctx, onCommittedEntry: null);

    internal static ValueTask CreatePredefinedAsync(PredefinedToken token, IEnumerable<Player> creators, int count,
        ResolutionContext ctx, bool entersTapped) =>
        CreateForPlayersAsync(PredefinedSpec(token), creators.Select(player => (player, count)), ctx,
            onCommittedEntry: null, entersTapped);

    private static async ValueTask CreateForPlayersAsync(TokenSpec spec, IEnumerable<(Player Creator, int Count)> batches,
        ResolutionContext ctx, Action<Permanent, ObjectRef>? onCommittedEntry, bool entersTapped = false)
    {
        List<ZoneService.NewEntry> entries = [];
        foreach (var (player, count) in batches)
        {
            if (count > 0 && player.IsInGame
                && await PrepareCreationAsync(new(player, spec, count) { EntersTapped = entersTapped }, ctx).ConfigureAwait(false) is { } intent
                && intent.Controller.IsInGame)
                entries.AddRange(NewEntries(intent));
        }
        if (entries.Count == 0) return;
        var zones = ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(entries[0].Controller)
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        if (onCommittedEntry is not null && zones.IsMovingSimultaneously)
            throw new InvalidOperationException("Token entry receipts require an independently awaited entry batch.");
        await zones.PutNewObjectsOntoBattlefieldAsync(entries, ctx, entersTapped, auraEntry: null,
            onCommittedEntry: onCommittedEntry).ConfigureAwait(false);
    }

    internal static async ValueTask CreateTogetherAsync(Player controller, ImmutableArray<TokenCreationPart> parts,
        ResolutionContext ctx, bool attachRoles = false)
    {
        if (controller.HasLost || parts.IsDefaultOrEmpty || !parts.Any(static part => part.Count > 0)) return;
        var first = parts[0];
        var proposed = new TokenCreationIntent(controller, first.Spec, first.Count)
        {
            EntersTapped = first.EntersTapped,
            Additional = parts.RemoveAt(0),
        };
        if (await PrepareCreationAsync(proposed, ctx).ConfigureAwait(false) is { } intent)
            await EnterCreationAsync(intent, ctx, attachRoles: attachRoles).ConfigureAwait(false);
    }

    private static ValueTask EnterCreationAsync(TokenCreationIntent intent, ResolutionContext ctx, ZoneService? fallback = null,
        int plusOneCounters = 0, AuraEntry? auraEntry = null, Action<Permanent, ObjectRef>? onCommittedEntry = null,
        bool attachRoles = false)
    {
        var zones = ResolvingGame.Zones(ctx, fallback) ?? ZoneServiceRegistry.Get(intent.Controller)
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        var attachments = attachRoles ? new AuraEntry?[intent.TotalCount] : null;
        var entries = NewEntries(intent, attachments);
        if (attachRoles) auraEntry = AuraEntry.AttachedTo(null);
        if (intent.Additional.IsEmpty)
            return zones.PutNewObjectsOntoBattlefieldAsync(entries, ctx, intent.EntersTapped, auraEntry,
                onCommittedEntry: onCommittedEntry, plusOneCountersOnEnter: plusOneCounters, attachments: attachments);
        var tapped = 0;
        for (var i = 0; i < intent.PartCount; i++)
        {
            var part = intent.PartAt(i);
            if (part.EntersTapped) tapped += Math.Max(part.Count, 0);
        }
        HashSet<Card>? tappedEntries = null;
        if (tapped > 0 && tapped < entries.Length)
        {
            tappedEntries = new(tapped);
            var index = 0;
            for (var group = 0; group < intent.PartCount; group++)
            {
                var part = intent.PartAt(group);
                for (var i = 0; i < part.Count; i++, index++)
                    if (part.EntersTapped) tappedEntries.Add(entries[index].Object);
            }
        }
        return zones.PutNewObjectsOntoBattlefieldAsync(entries, ctx, entersTapped: tapped == entries.Length,
            auraEntry, onCommittedEntry: onCommittedEntry, tappedEntries: tappedEntries, plusOneCountersOnEnter: plusOneCounters,
            attachments: attachments);
    }

    private static async ValueTask<TokenCreationIntent?> PrepareCreationAsync(TokenCreationIntent intent,
        ResolutionContext ctx) =>
        intent.Controller.Replacements is not { } replacements ? intent
            : await replacements.ApplyAsync(intent, ctx).ConfigureAwait(false) is { TotalCount: > 0 } replaced ? replaced : null;

    private static ZoneService.NewEntry[] NewEntries(TokenCreationIntent intent, AuraEntry?[]? attachments = null)
    {
        var entries = new ZoneService.NewEntry[intent.TotalCount];
        var index = 0;
        for (var group = 0; group < intent.PartCount; group++)
        {
            var part = intent.PartAt(group);
            for (var i = 0; i < part.Count; i++, index++)
            {
                entries[index] = new(BuildCreatedToken(part.Spec, intent.Controller), intent.Controller);
                if (attachments is not null) attachments[index] = (part.Spec as PredefinedTokenSpec)?.Attachment;
            }
        }
        return entries;
    }

    private static Permanent BuildCreatedToken(TokenSpec spec, Player controller) =>
        spec.Predefined is { } predefined ? BuildPredefined(predefined, controller) : BuildToken(spec, controller);

    // CR 111.2, 614.16: the replacing effect sees the whole creation before the entrants are built.
    internal static async ValueTask<ZoneService.NewEntry[]> PrepareNewEntriesAsync(TokenSpec spec, Player controller,
        int count, ResolutionContext ctx) =>
        count > 0 && controller.IsInGame &&
        await PrepareCreationAsync(new(controller, spec, count), ctx).ConfigureAwait(false) is { Controller.IsInGame: true } intent
            ? NewEntries(intent) : [];

    // CR 111.1, 614.6. An instruction or replacement may contribute entries before any move commits.
    internal static ZoneService.NewEntry[] PrepareNewEntries(TokenSpec spec, Player controller)
    {
        return PrepareCreation(spec, controller, 1, null) is { } intent ? NewEntries(intent) : [];
    }

    private static Creature BuildToken(TokenSpec spec, Player controller)
    {
        var token = new Creature(
            spec.Name, manaCost: "",
            power: spec.Power, toughness: spec.Toughness,
            subtypes: spec.Subtypes ?? Array.Empty<CardSubtype>())
        {
            Owner = controller,
            Controller = controller,
            IsToken = true,
            HasSummoningSickness = true,
        };

        // CR 111.4 — stamp the token's colour identity. Always set the
        // override (even for null / empty input, where the explicit empty
        // override declares "colourless") so CardColors.GetColors stops
        // probing the empty mana cost and returns the authoritative set.
        token.SetTokenColors(spec.Colors ?? Array.Empty<ManaColor>());

        // Before it enters, so state-based actions never see its 0/0 seed.
        if (spec.DefinedPowerToughness is { } defined) token.DefinePowerToughness(defined);
        if (spec.OwnModifier is { } modifier) token.DefinePowerToughnessModifier(modifier);

        foreach (var kw in spec.Keywords ?? Array.Empty<string>())
        {
            if (KeywordTriggers.RequiresValue(kw)) KeywordTriggers.ValidateValue(kw, value: null);
            token.AddAbility(new KeywordAbility(kw, token, controller));
            // CR 702.73a, 111.4 — a token created with changeling is every creature type, in every zone.
            if (string.Equals(kw, Changeling.Keyword, StringComparison.OrdinalIgnoreCase)) Changeling.Define(token);
        }
        foreach (var type in spec.ExtraTypes ?? Array.Empty<CardType>()) token.AddCardType(type);
        foreach (var supertype in spec.Supertypes ?? Array.Empty<CardSupertype>()) token.AddSupertype(supertype);
        List<CardData.Parsing.PrintedKeyword>? numbered = null;
        if (spec.Abilities is { } abilities)
        {
            foreach (var ability in abilities(token, controller))
            {
                token.AddAbility(ability);
                if (ability is KeywordAbility k && KeywordTriggers.RequiresValue(k.Keyword))
                    (numbered ??= []).Add(new(k.Keyword, k.Parameter, k.Arg));
            }
        }
        // CR 111.4, 702 — a keyword the token is created with is the ability it
        // stands for, not only the word. Bound after the abilities above, so a
        // copy that brought the ability does not get a second.
        var prowessCount = 0;
        foreach (var kw in spec.Keywords ?? Array.Empty<string>())
        {
            if (string.Equals(kw, Keywords.ProwessFactory.Keyword, StringComparison.OrdinalIgnoreCase))
            {
                prowessCount++;
                continue;
            }
            CardData.KeywordBinder.BindKeywordTrigger(
                token, new CardData.Parsing.PrintedKeyword(kw, null, null), controller);
        }
        if (prowessCount > 0 && controller.Game?.Services.Effects is { } effects)
            CardData.KeywordBinder.BindProwess(token, prowessCount, controller, effects);
        if (numbered is not null)
            CardData.KeywordBinder.BindNumbered(token, numbered, controller, effects: null, bindMarkers: false);
        // CR 707.2 — what a copy of this token copies: the characteristics
        // the effect that created it gave it.
        token.TokenDefinition = spec;

        return token;
    }

    /// <summary>
    /// CR 707.2, 707.3 — the token creation instruction uses the same snapshot as any
    /// other copy, including an existing copy effect, its exceptions and face-down values.
    /// </summary>
    public static TokenSpec CopiableValuesOf(Permanent token) =>
        AsTokenSpec(CopyEffects.CopiableValuesOf(token ?? throw new ArgumentNullException(nameof(token))));

    private static TokenSpec AsTokenSpec(CopyEffects.Snapshot snapshot)
    {
        var copied = snapshot.Spec;
        var values = copied.Values;
        var numbered = copied.KeywordValues.Where(k => !BloodthirstReplacement.IsKeyword(k.Keyword)).ToArray();
        var markers = values.Abilities.Select(a => a.Def).OfType<AbilityDef.Keyword>().ToArray();
        var bloodthirst = markers.Where(k => BloodthirstReplacement.IsKeyword(k.Name)).ToArray();
        var makeAbilities = snapshot.CreateAbilities;
        var seen = numbered.Select(k => k.Keyword).ToHashSet(StringComparer.OrdinalIgnoreCase);
        seen.Add(BloodthirstReplacement.Keyword);
        var spec = new TokenSpec(
            Named: values.Name,
            Power: values.Power ?? 0,
            Toughness: values.Toughness ?? 0,
            Subtypes: values.Subtypes.ToArray(),
            Keywords: markers.Select(k => k.Name).Where(k =>
                string.Equals(k, Keywords.ProwessFactory.Keyword, StringComparison.OrdinalIgnoreCase) || seen.Add(k)).ToArray(),
            Colors: values.Colors.ToArray(),
            DefinedPowerToughness: copied.DefinedPowerToughness,
            OwnModifier: copied.PowerToughnessModifier,
            ExtraTypes: values.Types.Where(t => t != CardType.Creature).ToArray(),
            Supertypes: values.Supertypes.ToArray(),
            Abilities: (token, controller) => numbered
                .Select(k => (IAbility)new KeywordAbility(k.Keyword, token, controller, arg: k.Value))
                .Concat(bloodthirst.Select(k => BloodthirstReplacement.Marker(token, controller, k.Value)))
                .Concat(makeAbilities?.Invoke(token, controller).Where(a => a is not KeywordAbility) ?? [])
                .Concat(snapshot.AddedAbilities(token, controller)));
        return values.Types.Contains(CardType.Creature) ? spec : new NoncreatureCopySpec(spec);
    }

    /// <summary>
    /// CR 707.2, 111.4 — "create a token that's a copy of <paramref name="source"/>", the one way
    /// every such effect makes its token(s) (Cackling Counterpart, Splinter Twin, populate, ...).
    /// The token has every copiable value of the source, abilities of every kind included: it is
    /// built as the card it copies is built (a definition card through
    /// <see cref="Majik.Core.Definitions.DefinitionBuild.Build(Majik.Core.Definitions.CardDefinition, Player)"/>,
    /// any other pool card through its original deck build), so what the build registers
    /// is its own and what it asks as it enters (CR 614.12) it asks. The effect's own "except ..."
    /// (CR 707.9) and the copy effects on the source (CR 707.3, 707.9b) are copiable values over
    /// that. A source that is no card of the pool (a token made from a spec, an object a test
    /// builds) is copied by its characteristics, with its abilities re-created for the token.
    /// Creating the tokens is a token creation like any other (CR 111.1, 614.1a).
    /// </summary>
    /// <param name="except">The effect's own exceptions (CR 707.9): "except it's 1/1", "except it has haste".</param>
    public static IReadOnlyList<Permanent> CreateCopies(
        Permanent source,
        Player controller,
        int count = 1,
        ZoneService? zones = null,
        CopyExceptions? except = null,
        bool entersTapped = false, ObjectRef? sourceObject = null, AuraEntry? auraEntry = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controller);
        var created = new List<Permanent>();
        zones ??= controller.Game?.Services.Zones;
        var copies = PrepareCopies(source, controller, count, zones, except, sourceObject);
        using var together = copies.Count > 1 ? zones?.Simultaneously() : null;
        foreach (var copy in copies)
        {
            using (copy)
                copy.Zones.PutNewObjectOntoBattlefield(copy.Token, controller: copy.Controller, entersTapped: entersTapped,
                    auraEntry: auraEntry, onEntered: created.Add);
        }
        return created;
    }

    public static async ValueTask<IReadOnlyList<Permanent>> CreateCopiesAsync(Permanent source, Player controller,
        ResolutionContext ctx, int count = 1, ZoneService? zones = null, CopyExceptions? except = null,
        bool entersTapped = false, ObjectRef? sourceObject = null, AuraEntry? auraEntry = null)
    {
        var created = new List<Permanent>();
        if (count <= 0) return created;
        var copies = await PrepareCopiesAsync(CopyEffects.CopiableValuesOf(source, except, sourceObject), controller, count,
            zones ?? controller.Game?.Services.Zones, ctx).ConfigureAwait(false);
        await PlaceCopiesAsync(copies, ctx, entersTapped, auraEntry, created).ConfigureAwait(false);
        return created;
    }

    // CR 101.4, 111.2, 614.16. The creators are in turn order; each has their own replacement intent.
    internal static async ValueTask CreateCopiesForPlayersAsync(CopyEffects.Snapshot copied,
        IEnumerable<Player> creators, int count, ResolutionContext ctx)
    {
        if (count <= 0) return;
        var copies = new List<PreparedCopy>();
        try
        {
            foreach (var player in creators)
                if (player.IsInGame)
                    copies.AddRange(await PrepareCopiesAsync(copied, player, count,
                        ResolvingGame.Zones(ctx, player.Game?.Services.Zones), ctx).ConfigureAwait(false));
        }
        catch
        {
            foreach (var copy in copies) copy.Dispose();
            throw;
        }
        await PlaceCopiesAsync(copies, ctx, tapped: false, attachment: null, created: null).ConfigureAwait(false);
    }

    internal static async ValueTask<IReadOnlyList<Permanent>> CreateCopiesOfEachAsync(
        IEnumerable<Permanent> sources, Player controller, int count, ResolutionContext ctx, ZoneService? zones = null)
    {
        zones ??= controller.Game?.Services.Zones;
        var created = new List<Permanent>();
        var copies = new List<PreparedCopy>();
        if (count > 0)
            foreach (var source in sources)
                copies.AddRange(await PrepareCopiesAsync(CopyEffects.CopiableValuesOf(source), controller, count, zones, ctx)
                    .ConfigureAwait(false));
        await PlaceCopiesAsync(copies, ctx, tapped: false, attachment: null, created).ConfigureAwait(false);
        return created;
    }

    // Rule 101.4, 614.12. The copies one instruction creates are one event, prepared together.
    private static async ValueTask PlaceCopiesAsync(IReadOnlyList<PreparedCopy> copies, ResolutionContext ctx, bool tapped,
        AuraEntry? attachment, List<Permanent>? created)
    {
        try
        {
            foreach (var game in copies.GroupBy(copy => copy.Zones)) // one, except for copies made outside a game
                await game.Key.PutNewObjectsOntoBattlefieldAsync(
                    game.Select(copy => new ZoneService.NewEntry(copy.Token, copy.Controller)).ToArray(),
                    ctx, tapped, attachment, created is null ? null : created.Add).ConfigureAwait(false);
        }
        finally
        {
            foreach (var copy in copies) copy.Dispose();
        }
    }

    internal static IReadOnlyList<Permanent> CreateCopiesOfEach(
        IEnumerable<Permanent> sources, Player controller, int count, ZoneService? zones = null)
    {
        zones ??= controller.Game?.Services.Zones;
        var created = new List<Permanent>();
        using (zones?.Simultaneously())
            foreach (var source in sources)
                foreach (var copy in PrepareCopies(source, controller, count, zones, null, null))
                    using (copy) copy.Zones.PutNewObjectOntoBattlefield(copy.Token, copy.Controller, onEntered: created.Add);
        return created;
    }

    private static IReadOnlyList<PreparedCopy> PrepareCopies(Permanent source, Player controller, int count,
        ZoneService? zones, CopyExceptions? except, ObjectRef? sourceObject)
    {
        if (count <= 0) return [];
        var copied = CopyEffects.CopiableValuesOf(source, except, sourceObject);

        // What a doubler sees; the tokens themselves are made below.
        var asSpec = AsTokenSpec(copied);
        var intent = new TokenCreationIntent(controller, asSpec, count);
        if ((controller.Replacements) is { } bus)
        {
            if (bus.Apply(intent) is not { } replaced) return [];
            intent = replaced;
        }

        return PrepareCopies(copied, asSpec, intent, zones);
    }

    // CR 616.1. Resolve replacement ordering before making the resulting copies.
    internal static async ValueTask<IReadOnlyList<PreparedCopy>> PrepareCopiesAsync(
        CopyEffects.Snapshot copied, Player controller, int count, ZoneService? zones, ResolutionContext ctx)
    {
        var asSpec = AsTokenSpec(copied);
        var intent = new TokenCreationIntent(controller, asSpec, count);
        if (controller.Replacements is { } replacements)
        {
            if (await replacements.ApplyAsync(intent, ctx).ConfigureAwait(false) is not { TotalCount: > 0 } replaced)
                return [];
            intent = replaced;
        }
        if (intent.Controller.HasLost) return [];
        return PrepareCopies(copied, asSpec, intent, zones);
    }

    private static IReadOnlyList<PreparedCopy> PrepareCopies(CopyEffects.Snapshot copied, TokenSpec asSpec,
        TokenCreationIntent intent, ZoneService? zones)
    {
        var copies = new PreparedCopy[intent.TotalCount];
        var index = 0;
        for (var group = 0; group < intent.PartCount; group++)
        {
            var part = intent.PartAt(group);
            for (var i = 0; i < part.Count; i++)
                copies[index++] = PrepareCopy(part.Spec == asSpec ? copied : null, part.Spec, intent.Controller, zones);
        }
        return copies;
    }

    // Rule 111.12. A resolving permanent spell copy becomes a token without a creation event or doubler.
    internal static async ValueTask ResolvePermanentCopyAsync(CopyEffects.Snapshot copy, Spells.Spell spell, ZoneService? zones, ResolutionContext ctx)
    {
        var attachment = copy.Spec.Values.Subtypes.Contains(CardSubtype.Aura)
            ? AuraEntry.AttachedTo(spell.ChosenTargets.FirstOrDefault()) : null;
        using var entry = PrepareCopy(copy, AsTokenSpec(copy), spell.Controller, zones);
        if (copy.Spec.Faces is { IsRoom: true } doors) entry.Token.SetCastFace(doors.AsSpellFace());
        // CR 702.138c, 707.10: a resolving copy carries the escape choice of its original.
        if (spell.WasCastForEscape) entry.Token.SetWasCastForEscape(true);
        var stamp = Definitions.PermanentCardGiftDef.EntryStamp(spell);
        var paid = spell.Program?.Additional ?? [];
        var cleanup = spell.Program?.Alternative.Cleanup;
        var evoked = cleanup == Spells.SpellProgram.StackCleanup.Evoke;
        var blitzed = cleanup == Spells.SpellProgram.StackCleanup.Blitz;
        if (spell.WasKicked || evoked || blitzed || !spell.SquadPaid.IsEmpty
            || paid.Any(static choice => choice.Offspring is not null))
        {
            var gift = stamp;
            var kicked = spell.WasKicked;
            // CR 614.1c, 707.10: "if it was kicked, it enters with" asks the object that is entering.
            if (kicked && entry.Token is Card entering)
                entering.SetKicks(spell.Kicks);
            // CR 400.7d, 707.10. The copied spell's paid costs belong to this new permanent.
            stamp = (entrant, reference) =>
            {
                if (kicked) entrant.SetKicks(spell.Kicks);
                if (entrant is Permanent permanent)
                {
                    if (evoked) permanent.EvokeWasPaid = true;
                    if (blitzed) permanent.BlitzWasPaid = true;
                }
                entrant.RecordSquadPayments(spell.SquadPaid);
                foreach (var choice in paid)
                    if (choice.Offspring is { } offspring) entrant.RecordOffspringPayment(offspring);
                gift?.Invoke(entrant, reference);
            };
        }
        var sneaked = spell.Program?.Alternative.TurnKeyword == Costs.AlternativePriceKeyword.Sneak;
        await entry.Zones.PutNewObjectOntoBattlefieldAsync(entry.Token, spell.Controller, ctx, ZoneType.Stack, sneaked,
            attachment, static _ => { }, castX: spell.ChosenX, onCommittedEntry: stamp,
            onSettledEntry: sneaked ? Combat.EntersAttacking.PaidAttackerEntry(spell) : null).ConfigureAwait(false);
    }

    internal sealed record PreparedCopy(Permanent Token, Player Controller, ZoneService Zones, Action Abandon) : IDisposable
    {
        public void Dispose()
        {
            if (Token.Zone != ZoneType.Battlefield)
                Zones.AfterTheseMoves(() => { if (Token.Zone != ZoneType.Battlefield) Abandon(); });
        }
    }

    private static PreparedCopy PrepareCopy(CopyEffects.Snapshot? copied, TokenSpec spec, Player controller, ZoneService? zones)
    {
        var game = controller.Game ?? Game.GameBuilder.BuildDetached();
        var build = new CopiedRegistrations(game.Services);
        Permanent? donor = null;
        if (copied?.PrintedBuild is { } printed)
        {
            using var scope = game.EnterScope();
            donor = (Permanent)printed.Build(controller, game.Services);
        }
        // Card construction needs a display name. The layer 1 snapshot supplies the empty
        // rules name for a face-up copy of a face-down object (Rules 707.2, 708.2a).
        var token = donor ?? BuildCreatedToken(spec.Name.Length == 0 ? spec with { Named = "Token" } : spec, controller);
        var otherFace = PrepareCopyFaces(token, copied);
        // CR 707.9b: the printed build has none of the exceptions' abilities.
        if (donor is not null)
            foreach (var ability in copied!.AddedAbilities(token, controller)) token.AddAbility(ability);
        token.IsToken = true;
        token.HasSummoningSickness = true;
        // Rule 111.3: the creation instruction supplies the token's own printed characteristics.
        // These are also read directly for mana value, colours and printed P/T.
        if (otherFace is null && copied is { Spec.Values: var values })
        {
            token.SetPrintedManaCost(values.ManaCost);
            token.SetTokenColors(values.Colors.ToArray());
            foreach (var type in values.Types) token.AddCardType(type);
            foreach (var subtype in values.Subtypes) token.AddSubtype(subtype);
            // CR 205.4, 707.9b: a printed build has the card's supertypes, without the exceptions' changes.
            token.SetPrintedSupertypes(values.Supertypes);
            if (values.Power is { } power && values.Toughness is { } toughness)
                token.SetPrintedPowerToughness(power, toughness);
        }
        copied ??= CopyEffects.CopiableValuesOf(token);

        var gifts = new CopyGifts(token, ObjectTracking.NextBattlefieldObject);
        build.Collect(token, game, gifts);
        gifts.OwnTokenBuild();
        // CR 707.9b — a subsequent copy also takes the exceptions in this snapshot.
        var effects = game.Services.Effects;
        var copy = CopyEffects.RegisterValues(effects, token, copied, false, ObjectTracking.NextBattlefieldObject, gifts, otherFace);
        return new PreparedCopy(token, controller, zones ?? game.Services.Zones, () => effects.Unregister(copy));
    }

    private static CopyEffects.Snapshot? PrepareCopyFaces(Permanent token, CopyEffects.Snapshot? copied)
    {
        if (copied?.BackFaceUp is not { } backUp)
        {
            if (copied?.Spec.Faces is { IsFlip: true } flip)
            {
                token.PrintedDefinition = flip.Definition;
                return null;
            }
            // A single-faced permanent can itself be copying either face (CR 707.8).
            if (token.MdfcState is not null) token.KeepOnlyUpFace();
            if (copied?.Spec.Faces is { IsRoom: false, Definition.Faces.Count: > 1 } supplied && supplied.Faces.FirstOrDefault() is { } face)
            {
                token.PrintedDefinition = new Definitions.CardDefinition(face.Printed.Name, Definitions.Layout.Normal,
                    Definitions.Seq.Of(face), $"token:{supplied.Definition.DefinitionKey}/{supplied.Selection}");
            }
            return null;
        }

        if (copied.SameOnBothFaces)
        {
            // An ordinary copy effect applies whichever face of its double-faced source is up.
            token.KeepOnlyUpFace();
            var values = copied.Spec.Values;
            var back = new CardData.MDFCs.BackFaceCharacteristics(values.Name, values.Types.Contains(CardType.Creature),
                values.Power ?? 0, values.Toughness ?? 0, [.. values.Types], [.. values.Subtypes],
                [.. values.Supertypes], colors: [.. values.Colors]);
            token.MdfcState = new CardData.MDFCs.MdfcState(values.Name, values.Name, back);
            if (backUp) token.MdfcState.TurnBackFaceUpToEnter();
            return copied with { BackFaceUp = !backUp };
        }

        // Read the other printed face before entry, while no battlefield effect applies. Choosing
        // the initial face does not transform a permanent (CR 707.8a, 712.11a).
        var faces = token.MdfcState!;
        if (backUp) faces.ReturnToFrontFace(); else faces.TurnBackFaceUpToEnter();
        var other = CopyEffects.CopiableValuesOf(token);
        foreach (var exception in copied.FaceExceptions) other = other.Apply(exception);
        if (backUp) faces.TurnBackFaceUpToEnter(); else faces.ReturnToFrontFace();
        return other;
    }

    /// <summary>
    /// CR 111 / CR 614 — bus-aware "create one or more tokens" entry point.
    /// Publishes a <see cref="TokenCreationIntent"/> through
    /// <paramref name="replacements"/> (when supplied) so token-doubling
    /// replacements (Doubling Season, Parallel Lives, Anointed Procession)
    /// can rewrite the count before any token is minted, then mints the
    /// post-replacement <c>Count</c> copies via
    /// <see cref="CreateOnBattlefield(TokenSpec, Player, ZoneService?)"/>.
    ///
    /// Returns the list of minted tokens (empty when the intent was
    /// cancelled or its count fell to zero). Callers that need a single
    /// token can continue calling the single-token overload directly;
    /// this overload is the recommended path whenever the number of
    /// tokens shipped is part of the printed effect ("Create two 1/1
    /// Soldier tokens", etc.).
    ///
    /// CR 616.1c — each registered doubler fires at most once per intent;
    /// two Parallel Lives stack multiplicatively (1 → 2 → 4).
    /// </summary>
    public static IReadOnlyList<Creature> CreateOnBattlefield(
        TokenSpec spec,
        Player controller,
        int count,
        ZoneService? zones,
        ReplacementBus? replacements,
        bool entersTapped = false)
    {
        if (spec == null) throw new ArgumentNullException(nameof(spec));
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        return PrepareCreation(spec, controller, count, replacements, entersTapped) is { } intent
            ? MintCreatures(intent, zones) : [];
    }

    private static List<Creature> MintCreatures(TokenCreationIntent intent, ZoneService? zones)
    {
        var minted = new List<Creature>(intent.TotalCount);
        zones ??= ZoneServiceRegistry.Get(intent.Controller);
        using var together = intent.TotalCount > 1 ? zones?.Simultaneously() : null;
        for (var group = 0; group < intent.PartCount; group++)
        {
            var part = intent.PartAt(group);
            for (var i = 0; i < part.Count; i++)
            {
                if (part.Spec.Predefined is not { } predefined)
                    minted.Add(Mint(part.Spec, intent.Controller, zones, part.EntersTapped));
                else
                {
                    var token = MintPredefined(predefined, intent.Controller, zones, part.EntersTapped, 0);
                    if (predefined.Type == CardType.Creature) minted.Add((Creature)token);
                }
            }
        }
        return minted;
    }

    private static TokenCreationIntent? PrepareCreation(TokenSpec spec, Player controller, int count,
        ReplacementBus? replacements, bool entersTapped = false)
    {
        if (count <= 0) return null;
        var intent = new TokenCreationIntent(controller, spec, count) { EntersTapped = entersTapped };
        // CR 614.1a. The real game's bus applies to creation even when the caller has none.
        replacements ??= controller.Replacements;
        if (replacements is not null)
            return replacements.Apply(intent) is { TotalCount: > 0 } replaced ? replaced : null;
        return intent;
    }

    /// <summary>
    /// CR 111.10 — create <paramref name="count"/> of a predefined token. The
    /// one maker of these tokens: the card that creates one names it and adds
    /// nothing. It is one <see cref="TokenCreationIntent"/> on the controller's
    /// replacement bus, so token doublers apply (CR 111.1, 614.1a).
    /// </summary>
    /// <param name="plusOneCounters">The +1/+1 counters each enters with
    /// (CR 701.53a: incubate N creates an Incubator with N of them).</param>
    /// <param name="attachedTo">The creature a Role token is created attached
    /// to (CR 111.10j-r). A Role is not created attached to nothing, or to an
    /// object it can't enchant (CR 303.4i).</param>
    public static IReadOnlyList<Permanent> CreatePredefined(
        PredefinedToken token, Player controller, int count = 1, ZoneService? zones = null, bool entersTapped = false,
        int plusOneCounters = 0, Permanent? attachedTo = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(controller);
        if (count <= 0) return Array.Empty<Permanent>();

        if (PrepareCreation(PredefinedSpec(token), controller, count, null, entersTapped) is not { } intent)
            return Array.Empty<Permanent>();

        var made = new List<Permanent>();
        zones ??= ZoneServiceRegistry.Get(intent.Controller);
        var batched = intent.TotalCount > 1 || intent.Spec.Predefined is null;
        if (batched) zones ??= Game.GameBuilder.BuildDetached().Services.Zones;
        using var together = batched ? zones!.Simultaneously() : null;
        for (var group = 0; group < intent.PartCount; group++)
        {
            var part = intent.PartAt(group);
            for (var i = 0; i < part.Count; i++)
            {
                if (part.Spec.Predefined is { IsAura: true } role)
                    MintRole(role, intent.Controller, attachedTo, zones, made.Add);
                else if (part.Spec.Predefined is { } predefined)
                    made.Add(MintPredefined(predefined, intent.Controller, zones, part.EntersTapped, plusOneCounters));
                else
                    zones!.ContributeNewObject(BuildToken(part.Spec, intent.Controller), intent.Controller,
                        part.EntersTapped, plusOneCounters, made.Add);
            }
        }
        return made;
    }

    internal static TokenSpec MiteSpec(int power, int toughness, int toxic, bool cantBlock) =>
        new(power, toughness, [CardSubtype.Phyrexian, CardSubtype.Mite], Colors: [], ExtraTypes: [CardType.Artifact],
            Abilities: (token, controller) =>
            {
                List<IAbility> abilities = [];
                if (toxic > 0) abilities.Add(new KeywordAbility("toxic", token, controller, arg: toxic));
                if (cantBlock) abilities.Add(new KeywordAbility(CombatAbilities.CantBlock, token, controller));
                return abilities;
            });

    internal static TokenSpec PredefinedSpec(PredefinedToken token) => new PredefinedTokenSpec(token);

    private sealed record PredefinedTokenSpec(PredefinedToken Kind) : TokenSpec(
        Kind.Size?.Power ?? 0, Kind.Size?.Toughness ?? 0, Kind.Subtypes, Colors: Kind.Colors, Named: Kind.StatedName)
    {
        internal AuraEntry? Attachment { get; init; }
        internal override PredefinedToken Predefined => Kind;
        internal override bool IsCreature => Kind.Type == CardType.Creature;
    }

    private sealed record NoncreatureCopySpec : TokenSpec
    {
        internal NoncreatureCopySpec(TokenSpec spec) : base(spec.Power, spec.Toughness, spec.Subtypes, spec.Keywords,
            spec.Colors, spec.DefinedPowerToughness, spec.OwnModifier, spec.ExtraTypes, spec.Abilities, spec.Supertypes, spec.Named) { }

        internal override bool IsCreature => false;
    }

    // ── Role tokens (CR 111.10j-r, 303.7) ───────────────────────────────

    private static void MintRole(PredefinedToken role, Player controller, Permanent? host, ZoneService? zones,
        Action<Permanent> onEntered)
    {
        var aura = BuildRole(role, controller);
        ZoneService.PutNewObjectOntoBattlefield(aura, controller, zones,
            auraEntry: AuraEntry.AttachedTo(host), onEntered: onEntered);
    }

    private static Permanent BuildRole(PredefinedToken role, Player controller)
    {
        var aura = new Enchantment(role.TokenName, manaCost: "", subtypes: role.Subtypes)
        {
            Owner = controller,
            Controller = controller,
            IsToken = true,
        };
        aura.SetTokenColors(role.Colors);

        if (role == PredefinedToken.WickedRole) aura.AddAbility(WickedDrain(aura, controller));
        // CR 611.3a — its static abilities work while it is on the battlefield.
        if (controller.Game?.Services.Effects is { } effects)
        {
            foreach (var build in RoleStatics(role, aura))
            {
                aura.AddBattlefieldRegistration(() =>
                {
                    var effect = build();
                    effects.Register(effect);
                    return () => effects.Unregister(effect);
                });
            }
        }

        aura.PrintedBuild = role;
        return aura;
    }

    /// <summary>The Role's "Enchanted creature …" abilities, as the continuous
    /// effects they are (CR 613.4b, 613.4c, 613.1f).</summary>
    private static IEnumerable<Func<ContinuousEffect>> RoleStatics(PredefinedToken role, Permanent aura)
    {
        if (role == PredefinedToken.CursedRole)
        {
            yield return () => PtEffects.AuraSetBasePt(aura, 1, 1);
            yield break;
        }
        if (role == PredefinedToken.YoungHeroRole)
        {
            yield return () => AbilityEffects.AttachedHas(aura, GrantedAbility.Triggered(
                "Whenever this creature attacks, if its toughness is 3 or less, put a +1/+1 counter on it.", YoungHeroGrowth));
            yield break;
        }
        if (role == PredefinedToken.VirtuousRole)
        {
            yield return () => PtEffects.AttachedBoost(aura, EnchantmentsYouControl, EnchantmentsYouControl);
            yield break;
        }

        yield return () => PtEffects.AttachedBoost(aura, power: 1, toughness: 1);
        if (role == PredefinedToken.MonsterRole)
            yield return () => AbilityEffects.AttachedHas(aura, GrantedAbility.Keyword("Trample"));
        else if (role == PredefinedToken.RoyalRole)
        {
            // CR 702.21a — ward is the keyword and the triggered ability it stands for.
            yield return () => AbilityEffects.AttachedHas(aura, GrantedAbility.Keyword("Ward", 1));
            yield return () => AbilityEffects.AttachedHas(aura, GrantedAbility.Triggered("ward {1}", RoyalWard));
        }
        else if (role == PredefinedToken.SorcererRole)
            yield return () => AbilityEffects.AttachedHas(aura, GrantedAbility.Triggered("Whenever this creature attacks, scry 1.", SorcererScry));
    }

    /// <summary>"For each enchantment you control": the Role's controller's.</summary>
    private static Quantity EnchantmentsYouControl =>
        Quantity.Count(Selector.Permanents((ObjectFilter.Is(CardType.Enchantment)) & ObjectFilter.YouControl));

    /// <summary>"ward {1}" (CR 702.21a).</summary>
    private static IAbility RoyalWard(Permanent bearer) =>
        Majik.Core.Keywords.WardTriggerWiring.Build(
            new Majik.Core.Keywords.WardEffect(bearer, ManaCost.Parse("{1}")), bearer.Controller ?? bearer.Owner!);

    /// <summary>"Whenever this creature attacks, scry 1."</summary>
    private static IAbility SorcererScry(Permanent bearer)
    {
        var builtFor = bearer.Controller ?? bearer.Owner!;
        return new TriggeredAbility(
            source: bearer,
            controller: builtFor,
            condition: Triggers.OnAttackSelf(bearer),
            effects: new[] { ScryOne.ToResolveEffect()(bearer, builtFor, null, -1) },
            activeZones: new[] { ZoneType.Battlefield });
    }

    private static readonly Majik.Core.CardData.Definitions.ScrySelfEffectDef ScryOne = new() { Amount = 1 };

    /// <summary>"Whenever this creature attacks, if its toughness is 3 or
    /// less, put a +1/+1 counter on it." The condition is checked as it
    /// triggers and again as it resolves (CR 603.4).</summary>
    private static IAbility YoungHeroGrowth(Permanent bearer) =>
        new TriggeredAbility(
            source: bearer,
            controller: bearer.Controller ?? bearer.Owner!,
            condition: Triggers.OnAttackSelf(bearer),
            effects: new[]
            {
                new Effect("put a +1/+1 counter on it", ctx =>
                {
                    // CR 400.7, 603.4. Test the enchanted creature that actually attacked.
                    if (ctx.CurrentSource(bearer) is { } self && self.GetEffectiveToughness() <= 3)
                        CountersService.Add(self, Majik.Core.Counters.CounterType.PlusOnePlusOne);
                    return ValueTask.CompletedTask;
                }),
            },
            interveningIf: () => bearer.GetEffectiveToughness() <= 3,
            activeZones: new[] { ZoneType.Battlefield });

    /// <summary>"When this token is put into a graveyard from the battlefield,
    /// each opponent loses 1 life."</summary>
    private static TriggeredAbility WickedDrain(Permanent aura, Player controller) =>
        new(
            source: aura,
            controller: controller,
            condition: Triggers.OnDies(aura),
            effects: new[] { EachOpponentLosesOne.ToResolveEffect()(aura, controller, null, -1) },
            activeZones: new[] { ZoneType.Battlefield });

    private static readonly Majik.Core.CardData.Definitions.LoseLifeEachOpponentEffectDef EachOpponentLosesOne = new() { Amount = 1 };

    private static Permanent MintPredefined(
        PredefinedToken token, Player controller, ZoneService? zones, bool entersTapped, int plusOneCounters)
    {
        var permanent = BuildPredefined(token, controller);
        ZoneService.PutNewObjectOntoBattlefield(permanent, controller, zones, entersTapped: entersTapped, plusOneCounters: plusOneCounters);
        return permanent;
    }

    internal static Permanent BuildPredefined(PredefinedToken token, Player controller)
    {
        if (token.IsAura) return BuildRole(token, controller);
        // CR 111.10d — the Walker is a creature with no abilities.
        if (token.Size is not null)
            return BuildToken(PredefinedSpec(token), controller);

        Permanent permanent = token.Type == CardType.Enchantment
            ? new Enchantment(token.TokenName, manaCost: "", subtypes: token.Subtypes)
            : new Artifact(token.TokenName, "", subtypes: token.Subtypes);
        permanent.Owner = controller;
        permanent.Controller = controller;
        permanent.IsToken = true;
        // CR 111.10 — every predefined token but the Walker is colorless.
        permanent.SetTokenColors(token.Colors);
        if (token.BackFace is { } back)
        {
            // CR 111.10i, 712.6c-d — a double-faced token: the quoted ability is its front face's.
            permanent.MdfcState = new Majik.Core.CardData.MDFCs.MdfcState(
                token.TokenName, back.Name,
                new Majik.Core.CardData.MDFCs.BackFaceCharacteristics(
                    back.Name, back.Types.Contains(CardType.Creature), back.Power, back.Toughness, back.Types, back.Subtypes));
            foreach (var ability in PredefinedAbilities(token, permanent, controller)) permanent.AddFrontFaceAbility(ability);
        }
        else
        {
            foreach (var ability in PredefinedAbilities(token, permanent, controller)) permanent.AddAbility(ability);
        }

        permanent.PrintedBuild = token;
        return permanent;
    }

    /// <summary>
    /// CR 701.47a — the token amass creates: a 0/0 black [subtype] Army
    /// creature token. One <see cref="TokenCreationIntent"/> on the
    /// controller's replacement bus, as every token creation is (CR 111.1,
    /// 614.1a), so a token doubler makes more and all of them are returned;
    /// none when a replacement makes none. <see cref="Keywords.AmassAction"/>
    /// then puts the counters on the one the player chooses.
    /// </summary>
    public static IReadOnlyList<Creature> CreateArmy(
        Player controller,
        CardSubtype subtype,
        ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var spec = ArmySpec(subtype);
        return CreateOnBattlefield(spec, controller, count: 1, zones, replacements: null);
    }

    internal static TokenSpec ArmySpec(CardSubtype subtype) =>
        new(0, 0, subtype == CardSubtype.Army ? [CardSubtype.Army] : [subtype, CardSubtype.Army],
            Colors: [ManaColor.Black]);

    /// <summary>One Treasure (CR 111.10a): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreateTreasure(Player controller, ZoneService? zones = null, bool entersTapped = false) =>
        (Artifact)CreatePredefined(PredefinedToken.Treasure, controller, zones: zones, entersTapped: entersTapped)[0];

    /// <summary>One Clue (CR 111.10f): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreateClue(Player controller, ZoneService? zones = null) =>
        (Artifact)CreatePredefined(PredefinedToken.Clue, controller, zones: zones)[0];

    /// <summary>One Food (CR 111.10b): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreateFood(Player controller, ZoneService? zones = null) =>
        (Artifact)CreatePredefined(PredefinedToken.Food, controller, zones: zones)[0];

    /// <summary>One Blood (CR 111.10g): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreateBlood(Player controller, ZoneService? zones = null) =>
        (Artifact)CreatePredefined(PredefinedToken.Blood, controller, zones: zones)[0];

    /// <summary>One Map (CR 111.10s): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreateMap(Player controller, ZoneService? zones = null) =>
        (Artifact)CreatePredefined(PredefinedToken.Map, controller, zones: zones)[0];

    /// <summary>One Powerstone (CR 111.10h): <see cref="CreatePredefined"/>.</summary>
    public static Artifact CreatePowerstone(Player controller, ZoneService? zones = null) =>
        (Artifact)CreatePredefined(PredefinedToken.Powerstone, controller, zones: zones)[0];

    /// <summary>One Shard (CR 111.10e): <see cref="CreatePredefined"/>.</summary>
    public static Enchantment CreateShard(Player controller, ZoneService? zones = null) =>
        (Enchantment)CreatePredefined(PredefinedToken.Shard, controller, zones: zones)[0];

    /// <summary>
    /// CR 111.10h — "This mana can't be spent to cast a nonartifact spell", so
    /// it also pays for any ability. A static so equal restrictions share one
    /// instance (delegate references compare by identity).
    /// </summary>
    public static readonly SpendRestriction PowerstoneSpendRestriction =
        new("artifact spell",
            spell => spell?.Card != null && CurrentCharacteristics.HasType(spell.Card, CardType.Artifact),
            abilityPredicate: static _ => true);

    /// <summary>Eldrazi Spawn (CR 111.10): colorless creature token, 0/1, with
    /// "Sacrifice this creature: Add {C}." mana ability. CR 605.1 — the
    /// sacrifice rides the activation as a non-{T} additional cost (no tap):
    /// activating the ability sacrifices the token (CR 701.16, battlefield →
    /// owner's graveyard) and adds {C}. Because the cost has no {T}, the
    /// ability is usable even while the token is tapped or summoning-sick
    /// (CR 605.3a only gates {T} costs).</summary>
    public static Creature CreateEldraziSpawn(Player controller, ZoneService? zones = null)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));

        CardSubtype[] subtypes = [CardSubtype.Eldrazi, CardSubtype.Spawn];
        var token = new Creature(UnstatedName(subtypes), manaCost: "",
            power: 0, toughness: 1,
            subtypes: subtypes)
        {
            Owner = controller,
            Controller = controller,
            IsToken = true,
            HasSummoningSickness = true,
        };
        // CR 111.10, 605.1a. Spawn are colorless and pay by sacrificing their bearer without tapping.
        token.SetTokenColors(Array.Empty<ManaColor>());
        token.AddAbility(SpawnMana.Plain(token, controller, ColorlessMana, canActivate: null));

        // CR 111.1-2 — a token is put onto the battlefield from no zone (#3933).
        ZoneService.PutNewObjectOntoBattlefield(token, controller, zones);

        return token;
    }

    private static readonly TapManaDef SpawnMana = new(Seq.Of("{C}"), SacrificeSelf: true, Tap: false);
    private static readonly ManaCost ColorlessMana = ManaCost.Parse("{C}");

    /// <summary>The abilities of a predefined token, bound to
    /// <paramref name="source"/>. An effect reads "you" and its targets from the
    /// resolution, so a copy's ability is the copy's controller's.</summary>
    private static IEnumerable<IAbility> PredefinedAbilities(
        PredefinedToken token, Permanent source, Player controller)
    {
        if (token == PredefinedToken.Treasure)
            return new[] { "W", "U", "B", "R", "G" }.Select(pip => TreasureMana(source, controller, pip));
        if (token == PredefinedToken.Powerstone)
            return new[] { PowerstoneMana(source, controller) };
        if (token == PredefinedToken.Food) return new[] { FoodAbility(source, controller) };
        if (token == PredefinedToken.Clue) return new[] { ClueAbility(source, controller) };
        if (token == PredefinedToken.Blood) return new[] { BloodAbility(source, controller) };
        if (token == PredefinedToken.Map) return new[] { MapAbility(source, controller) };
        if (token == PredefinedToken.Shard) return new[] { ShardAbility(source, controller) };
        if (token == PredefinedToken.Gold)
            return new[] { "W", "U", "B", "R", "G" }.Select(pip => GoldMana(source, controller, pip));
        if (token == PredefinedToken.Junk) return new[] { JunkAbility(source, controller) };
        if (token == PredefinedToken.Lander) return new[] { LanderAbility(source, controller) };
        if (token == PredefinedToken.Incubator) return new[] { IncubatorAbility(source, controller) };
        throw new ArgumentOutOfRangeException(nameof(token), token.Name, "not a predefined token the engine makes");
    }

    /// <summary>"{T}, Sacrifice this token: Add one mana of any color." — one
    /// option per colour, so a mana picker can satisfy any pip.</summary>
    private static ManaAbility TreasureMana(Permanent source, Player controller, string pip) =>
        new(
            source: source,
            controller: controller,
            manaGenerated: ManaCost.Parse(pip),
            canActivateCheck: ManaRead.Cost(() => !source.IsTapped && source.IsPresentOnBattlefield),
            additionalCostPayer: _ => ManaAbilityCosts.SacrificeSource(source))
        {
            CostSacrificesOrDiscards = true,
            CostSacrificesOnlyItsSource = true,
            RebuildFor = (copy, you) => TreasureMana(copy, you, pip),
        };

    /// <summary>"Sacrifice this token: Add one mana of any color." (CR
    /// 111.10c) — no {T}, so a tapped Gold still pays (CR 605.3a gates only
    /// {T} costs).</summary>
    private static ManaAbility GoldMana(Permanent source, Player controller, string pip) =>
        new(
            source: source,
            controller: controller,
            manaGenerated: ManaCost.Parse(pip),
            canActivateCheck: ManaRead.Cost(() => source.IsPresentOnBattlefield),
            additionalCostPayer: _ => ManaAbilityCosts.SacrificeSource(source),
            tapsAsCost: false)
        {
            CostSacrificesOrDiscards = true,
            CostSacrificesOnlyItsSource = true,
            RebuildFor = (copy, you) => GoldMana(copy, you, pip),
        };

    /// <summary>"{T}: Add {C}. This mana can't be spent to cast a nonartifact
    /// spell."</summary>
    private static ManaAbility PowerstoneMana(Permanent source, Player controller) =>
        new(source, controller, ManaCost.Parse("C"), canActivateCheck: null, PowerstoneSpendRestriction)
        {
            RebuildFor = PowerstoneMana,
        };

    /// <summary>"{2}, {T}, Sacrifice this token: You gain 3 life."</summary>
    private static ActivatedAbility FoodAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Food, source, controller, "2", tap: true,
            static ctx =>
            {
                Fx.GainLife(ctx.Controller, 3);
                return ValueTask.CompletedTask;
            });

    /// <summary>"{2}, Sacrifice this token: Draw a card."</summary>
    private static ActivatedAbility ClueAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Clue, source, controller, "2", tap: false, static ctx => DrawOne(ctx));

    /// <summary>"{1}, {T}, Discard a card, Sacrifice this token: Draw a card."</summary>
    private static ActivatedAbility BloodAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Blood, source, controller, "1", tap: true, static ctx => DrawOne(ctx),
            new DiscardACardCost());

    /// <summary>"{2}, Sacrifice this token: Scry 1, then draw a card."</summary>
    private static ActivatedAbility ShardAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Shard, source, controller, "2", tap: false,
            static async ctx =>
            {
                var you = ctx.Controller;
                await Majik.Core.Keywords.ScryAction.RunAsync(you, 1, ctx, keepUnasked: true).ConfigureAwait(false);
                await DrawOne(ctx).ConfigureAwait(false);
            });

    /// <summary>"{1}, {T}, Sacrifice this token: Target creature you control
    /// explores. Activate only as a sorcery." (CR 701.44).</summary>
    private static ActivatedAbility MapAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Map, source, controller, "1", tap: true,
            static async ctx =>
            {
                // CR 608.2b — an illegal or absent target explores nothing.
                if (ctx.ChosenTargets is not [[Permanent target, ..], ..]) return;
                if (!target.IsPresentOnBattlefield || !target.IsEffectivelyCreature()) return;
                await Majik.Core.Keywords.ExploreAction.ExploreAsync(target, target.Ref, ctx).ConfigureAwait(false);
            },
            targets: new[]
            {
                Majik.Core.CardData.Definitions.TargetFilters.ToTargetRequest(
                    "creature_you_control", "explore", BotIntent.Buff),
            },
            sorcerySpeed: true);

    /// <summary>"{T}, Sacrifice this token: Exile the top card of your
    /// library. You may play that card this turn. Activate only as a
    /// sorcery." (CR 111.10t).</summary>
    private static ActivatedAbility JunkAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Junk, source, controller, mana: null, tap: true,
            static ctx =>
            {
                var you = ctx.Controller;
                // An empty library exiles nothing.
                if (you.Zones.Library.GetCards().FirstOrDefault() is not Card top) return ValueTask.CompletedTask;
                var zones = ResolvingGame.Zones(ctx, ZoneServiceRegistry.Get(you));
                if (zones is null) return ValueTask.CompletedTask;
                zones.MoveCard(top, ZoneType.Library, ZoneType.Exile);
                if (top.Zone != ZoneType.Exile) return ValueTask.CompletedTask;
                // CR 305.1, 601.2 — "play": a land is played, any other card
                // cast for its mana cost, until this turn's cleanup (CR 514.2).
                Majik.Core.Keywords.ExilePlayPermission.GrantUntil(
                    top, you, PermittedCastPrice.ItsManaCost, Majik.Core.Keywords.ExilePlayExpiry.EndOfTurn,
                    ResolvingGame.EventBus(ctx, Majik.Core.Events.EventBusRegistry.Get(you)));
                return ValueTask.CompletedTask;
            },
            sorcerySpeed: true);

    /// <summary>"{2}, {T}, Sacrifice this token: Search your library for a
    /// basic land card, put it onto the battlefield tapped, then shuffle."
    /// (CR 111.10u, 701.23): the one search verb of the card definitions.</summary>
    private static ActivatedAbility LanderAbility(Permanent source, Player controller) =>
        Ability(PredefinedToken.Lander, source, controller, "2", tap: true,
            BasicLandOntoTheBattlefieldTapped.ToResolveEffect()(source, controller, null, -1));

    private static readonly Majik.Core.CardData.Definitions.SearchLibraryEffectDef BasicLandOntoTheBattlefieldTapped = new()
    {
        CardType = nameof(CardType.Land),
        BasicLand = true,
        Destination = "battlefield_tapped",
    };

    private static async ValueTask DrawOne(ResolutionContext ctx)
    {
        await Fx.DrawCardsAsync(ctx.Controller, 1, ctx).ConfigureAwait(false);
    }

    private static ActivatedAbility Ability(
        PredefinedToken token, Permanent source, Player controller, string? mana, bool tap,
        Func<ResolutionContext, ValueTask> effect, ICost? otherCost = null,
        IReadOnlyList<TargetRequest>? targets = null, bool sorcerySpeed = false) =>
        Ability(token, source, controller, mana, tap, new Effect(token.AbilityText, effect), otherCost, targets, sorcerySpeed);

    /// <summary>"{2}: Transform this token." (CR 111.10i, 701.27).</summary>
    private static ActivatedAbility IncubatorAbility(Permanent source, Player controller) =>
        new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{2}")), default,
            new EffectDef.TransformSelf(), TimingDef.AnyTime).Bind(source, controller, PredefinedToken.Incubator.AbilityText);

    private static ActivatedAbility Ability(
        PredefinedToken token, Permanent source, Player controller, string? mana, bool tap,
        IEffect effect, ICost? otherCost = null,
        IReadOnlyList<TargetRequest>? targets = null, bool sorcerySpeed = false)
    {
        var costs = new List<ICost>();
        if (mana != null) costs.Add(new ManaCostCost(ManaCost.Parse(mana)));
        if (tap) costs.Add(AdditionalCost.Tap(source));
        if (otherCost != null) costs.Add(otherCost);
        if (token.SacrificesItself) costs.Add(AdditionalCost.Sacrifice(source));
        return new ActivatedAbility(
            source, controller,
            costs: costs,
            effects: new[] { effect },
            targetRequests: targets,
            sorcerySpeed: sorcerySpeed)
        {
            Label = token.AbilityText,
        };
    }

    /// <summary>"This token gets +1/+1 for each artifact you control."</summary>
    private static readonly PowerToughnessModifier PerArtifactYouControl =
        PowerToughnessModifier.Each(ctx => ctx.PermanentsYouControl(CardType.Artifact).Count()) with
        {
            PaymentRead = PaymentCharacteristicRead.Artifacts,
        };

    /// <summary>Construct (CR 111): a 0/0 colorless Construct artifact creature
    /// token with "This token gets +1/+1 for each artifact you control."
    /// (Urza's Saga, Karn, Scion of Urza and the cards that make the same
    /// token).</summary>
    public static Creature CreateConstruct(
        Player controller, ZoneService? zones = null, ContinuousEffectsService? effects = null)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));

        var spec = new TokenSpec(
            Power: 0,
            Toughness: 0,
            Subtypes: new[] { CardSubtype.Construct },
            // CR 105.2c / CR 111.4 — printed "0/0 colorless Construct
            // artifact creature token". Empty Colors = explicit colourless.
            Colors: Array.Empty<ManaColor>(),
            OwnModifier: PerArtifactYouControl,
            ExtraTypes: [CardType.Artifact]);

        var token = CreateOnBattlefield(spec, controller, zones);

        // The token reads its characteristics from the layer system.
        if (effects != null) token.ActiveEffects = effects;

        return token;
    }

    /// <summary>Plant (CR 111 / 111.4): a 0/1 green Plant creature token
    /// (Khalni Garden and the lands that read the same).</summary>
    public static Creature CreatePlant(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        return CreateOnBattlefield(
            new TokenSpec(
                Power: 0,
                Toughness: 1,
                Subtypes: new[] { CardSubtype.Plant },
                Keywords: null,
                Colors: new[] { ManaColor.Green }),
            controller);
    }
}
