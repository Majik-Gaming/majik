using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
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
    public void NoPrintedRegistrationOfAnImplementedPermanent_IsInForceWhileItIsFaceDown()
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
            // #4469 — a reversible card's row ("Forest // Forest") builds a card that cannot be copied at all.
            if (name.Split(" // ") is [var front, var back] && front == back) continue;
            try
            {
                if (Check(name, failures)) checkedCards++;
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

    // CR 712.8, 708.2a: a transforming permanent registers what the face that is up prints, turned over and back
    // it holds what it held (none twice, none left behind), and face down on its back it holds nothing printed.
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
    private static bool Check(string name, List<string> failures)
    {
        using var game = new TestGame(carol: new());
        if (game.Game.CreateCard(game.Alice, name) is not Permanent permanent) return false;

        var bears = permanent.HasType(CardType.Enchantment) && permanent.HasSubtype(CardSubtype.Aura)
            ? (Permanent)game.Enter(game.Alice, "Grizzly Bears")
            : null;
        var before = Others(game);
        game.Enter(game.Alice, permanent);
        if (bears is not null) permanent.AttachTo(bears);
        var up = Stripped(RegistrationInventory.Of(game.Services));

        permanent.MarkFaceDown();

        var live = game.Services.Effects.RegisteredEffects
            .Where(e => e.IsLive() && ReferenceEquals(e.StaticAbilityOf, permanent)).Select(e => e.GetType().Name)
            .Distinct().ToList();
        if (live.Count > 0) failures.Add($"{name}: face down, still a live effect of its static ability: {string.Join(", ", live)}");

        var id = $"card:{permanent.InstanceId}";
        var replacements = game.Services.Replacements.All
            .Where(r => RegistrationInventory.Bound(r).Split(',').Contains(id) && !game.Services.Replacements.IsGatedByItsSource(r) && !AppliesOnlyAsItEnters(r) && r is not Majik.Core.Definitions.IFaceReplacement)
            .Select(r => r.GetType().Name).Distinct().ToList();
        if (replacements.Count > 0) failures.Add($"{name}: face down, still a replacement it made applies: {string.Join(", ", replacements)}");

        Compare(name, "face down, the other stores", before, Others(game), failures);

        permanent.TurnFaceUp();
        Compare(name, "turned face up again", up, Stripped(RegistrationInventory.Of(game.Services)), failures);
        return true;
    }

    // A replacement of a definition-built card is wrapped in a FaceReplacement, which does not apply to a face-down
    // card of its own (CR 708.2a): held, not applied.

    /// <summary>The replacement is one of the entering card's own abilities (CR 614.12): the bus does not apply it
    /// to a card that enters face down, and it applies to nothing else.</summary>
    private static bool AppliesOnlyAsItEnters(object replacement) =>
        replacement is IReplacementEffect { EntryAbilitySource: not null };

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
