using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6082, CR 708.2a, 708.8 — whole-pool guard: a permanent that is face down has no abilities of its own, so
/// nothing its print registers is in force while it is. Every implemented permanent, three seats, entering as
/// it does in a game (an Aura on a Bear): turned face down, no live continuous effect has it as the source of
/// its static ability, no replacement it made applies, and every store other than the triggers (which
/// <c>TriggerManager</c> already refuses to fire) holds what it held before the card entered; turned face up,
/// the game holds again what it held with the card up. No allow-list: a card that registers in a new way is
/// covered without being listed, and every failing name is reported at once.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class FaceDownRegistrationsGuardTests(ITestOutputHelper output)
{
    [Fact]
    public async Task NoPrintedRegistrationOfAnImplementedPermanent_IsInForceWhileItIsFaceDown()
    {
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        names.Should().HaveCountGreaterThan(2000);

        var failures = new List<string>();
        var checkedCards = 0;
        var notPlaced = new List<string>();
        foreach (var name in names)
        {
            try
            {
                if (await Check(name, failures)) checkedCards++;
            }
            catch (Exception e)
            {
                notPlaced.Add($"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        output.WriteLine($"{checkedCards} permanents checked, {failures.Count} failures, {notPlaced.Count} not placed");
        foreach (var line in notPlaced) output.WriteLine("not placed: " + line);
        foreach (var failure in failures) output.WriteLine(failure);
        notPlaced.Should().BeEmpty("every implemented card can be placed here, or the guard does not cover it");
        failures.Should().BeEmpty();
    }

    // CR 712.8: only the current face registers. Forcing ordinal -1 on the back
    // exercises the registration primitive only. A double-faced permanent in
    // play cannot actually be turned face down by an effect.
    [Fact]
    public void ATransformingPermanent_HoldsTheRegistrationsOfTheFaceThatIsUp()
    {
        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        var failures = new List<string>();
        var transforming = 0;
        foreach (var name in names)
        {
            using var game = new TestGame(carol: new());
            if (game.Game.CreateCard(game.Alice, name) is not Permanent { MdfcState.BackFaceCharacteristics: not null } permanent) continue;
            transforming++;
            var before = Others(game);
            game.Enter(game.Alice, permanent);
            var front = Stripped(RegistrationInventory.Of(game.Services));

            permanent.MdfcState!.Transform();
            var back = Stripped(RegistrationInventory.Of(game.Services));
            permanent.MarkFaceDown();
            Compare(name, "its back face, face down, the other stores", before, Others(game), failures);
            permanent.TurnFaceUp();
            Compare(name, "its back face, turned face up again", back, Stripped(RegistrationInventory.Of(game.Services)), failures);
            permanent.MdfcState!.Transform();
            Compare(name, "its front face again", front, Stripped(RegistrationInventory.Of(game.Services)), failures);
        }

        output.WriteLine($"{transforming} transforming permanents, {failures.Count} failures");
        foreach (var failure in failures) output.WriteLine(failure);
        transforming.Should().BeGreaterThan(5, "the pool holds a handful of transforming permanents, and each is checked");
        failures.Should().BeEmpty();
    }

    /// <summary>False for a card that is not a permanent.</summary>
    private static async Task<bool> Check(string name, List<string> failures)
    {
        using var game = new TestGame(carol: new());
        // Capture before construction. A predicate or effect installed by a factory
        // may hold only an opaque token and no discoverable reference to its card.
        var services = game.Services;
        // Finality is a rule of the game, installed lazily by the first card that
        // mentions it (#6099). Give the empty game that rule first (CR 122.1h).
        FinalityCounterReplacement.Register(services.Replacements);
        var before = Stripped([.. RegistrationInventory.Registries(services), .. RegistrationInventory.TurnFacts(services)]);
        var originalEffects = services.Effects.RegisteredEffects.ToHashSet(ReferenceEqualityComparer.Instance);
        var originalReplacements = services.Replacements.All.ToHashSet(ReferenceEqualityComparer.Instance);
        if (game.Game.CreateCard(game.Alice, name) is not Permanent permanent) return false;

        // Build-time listeners track history or maintain effects even outside play
        // (#6099). Entry subscriptions must go away and their contributions are
        // checked against the pre-build stores, like every other registration.
        before.AddRange(RegistrationInventory.Handlers(services));
        before.Sort(StringComparer.Ordinal);
        var bears = permanent.HasType(CardType.Enchantment) && permanent.HasSubtype(CardSubtype.Aura)
            ? (Permanent)game.Enter(game.Alice, "Grizzly Bears")
            : null;
        game.Script(game.Alice).QueueCardName("Mind Stone");
        game.Script(game.Alice).QueueFromPile((ICard?)null); // decline optional copy
        // CR 702.136a. Take the counter when isolating printed registrations from an entry-created haste effect.
        game.Script(game.Alice).QueueYesNo(permanent.HasRiotMarker);
        game.AnswerReadAhead(game.Alice, permanent);
        await game.EnterAsync(game.Alice, permanent);
        // Some Auras require another kind of host. Exercise their actual battlefield
        // entries even when the generic Bear was not a legal choice on the move.
        if (bears is not null)
        {
            if (permanent.Zone != ZoneType.Battlefield) game.Place(game.Alice, permanent);
            permanent.AttachTo(bears);
        }
        if (permanent.Zone != ZoneType.Battlefield)
            throw new InvalidOperationException($"Expected a permanent in play, found it in {permanent.Zone}");
        var up = Inventory();

        permanent.MarkFaceDown();

        // A printed rule incorrectly modelled as a resolved effect has no
        // StaticAbilityOf. Judge everything added by this isolated build and entry.
        var live = services.Effects.RegisteredEffects
            .Where(e => !originalEffects.Contains(e) && e.IsLive())
            .Select(e => e.GetType().Name).Distinct().ToList();
        if (live.Count > 0) failures.Add($"{name}: face down, still a live effect: {string.Join(", ", live)}");

        // FaceReplacement.Applies itself rejects a face-down source.
        var replacements = services.Replacements.All
            .Where(r => !originalReplacements.Contains(r) && !services.Replacements.IsGatedByItsSource(r)
                && !InactiveOutsideItsZone(r) && r is not Majik.Core.Definitions.IFaceReplacement)
            .Concat(services.Replacements.Suppressors)
            .Select(r => r.GetType().Name).Distinct().ToList();
        if (replacements.Count > 0) failures.Add($"{name}: face down, still a replacement or suppressor: {string.Join(", ", replacements)}");

        Compare(name, "face down, the other stores", before, Others(game), failures);

        permanent.TurnFaceUp();
        Compare(name, "turned face up again", up, Inventory(), failures);
        return true;

        List<string> Inventory() => Stripped([.. RegistrationInventory.Of(services), .. RegistrationInventory.TurnFacts(services)]);

        bool InactiveOutsideItsZone(object replacement)
        {
            // The bus suppresses the entrant's own abilities (CR 614.12).
            if (replacement is IReplacementEffect { EntryAbilitySource: { } source })
                return ReferenceEquals(source, permanent);
            // Dredge works only in the graveyard. Give it enough cards to mill
            // so a missing zone check really would fail here (CR 702.52a).
            if (replacement is not IReplacementEffect<DrawCardIntent>
                { Tag: KeywordAbility { Keyword: "Dredge", Arg: int count } } dredge) return false;
            for (int i = 0; i < count; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
            return !dredge.Applies(new DrawCardIntent(game.Alice), []);
        }
    }

    /// <summary>The stores the face-down rule empties: the rule registries (casting, activation, attack, zone play,
    /// draw, untap, flash and the others) and the event handlers.</summary>
    private static List<string> Others(TestGame game) =>
        Stripped([.. RegistrationInventory.Registries(game.Services), .. RegistrationInventory.Handlers(game.Services),
            .. RegistrationInventory.TurnFacts(game.Services)]);

    private static List<string> Stripped(IEnumerable<string> lines) =>
        [.. lines.Select(line => Stamp().Replace(line, "")).Order(StringComparer.Ordinal)];

    private static void Compare(string name, string what, List<string> expected, List<string> actual, List<string> failures)
    {
        if (expected.SequenceEqual(actual, StringComparer.Ordinal)) return;
        var missing = expected.ToList();
        var extra = actual.Where(line => !missing.Remove(line)).ToList();
        failures.Add($"{name}: {what}: missing [{string.Join("; ", missing)}] extra [{string.Join("; ", extra)}]");
    }

    [GeneratedRegex(" @\\d+$")]
    private static partial Regex Stamp();
}
