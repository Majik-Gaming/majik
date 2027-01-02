using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #4191 review — the class: an Aura's OWN triggered ability ("Whenever
/// enchanted creature deals damage to an opponent, you may draw a card") is
/// controlled by the Aura's controller, so "you" and "an opponent" mean the
/// Aura's controller (CR 109.5, 603.3a), not the enchanted permanent's. Only
/// an ability the Aura GRANTS (quoted text, "Enchanted creature has
/// \"Whenever this creature ...\"") belongs to the enchanted permanent's
/// controller. Curiosity read both from the enchanted creature's controller.
/// <para>Inventory: every implemented Aura in the pool whose own text (quoted
/// granted abilities and reminder text removed) has a "When/Whenever
/// enchanted ..." trigger, with the player its words point at, reviewed
/// against the factory. A new such Aura fails until it is reviewed here.</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class AuraOwnTriggerControllerGuardTests
{
    /// <summary>Who the trigger's words name, as the factory reads it.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        // Scry uses the Aura's controller (CR 109.5, 603.3a).
        // AttachedAttackInAGameTests.AqueousFormScriesForItsControllerWhenAnOpponentsCreatureAttacks.
        ["Aqueous Form"] = "the Aura's controller",
        // Search uses the Aura's controller when the enchanted creature hits a player.
        ["One with Nature"] = "the Aura's controller",
        // Draw and life loss or a Treasure. AStolenAuraGoadsAndRewardsItsCurrentController
        // plays the generated triggers under the Aura's new controller.
        ["Coercive Impetus"] = "the Aura's controller",
        ["Shiny Impetus"] = "the Aura's controller",
        // WatchedAttachmentAttackInAGameTests separates the Aura's controller from the attacking creature's.
        ["Extra Arms"] = "the attacking creature deals damage to the target chosen by the Aura's controller",
        ["Parasitic Impetus"] = "the attacking creature's controller loses life and the Aura's controller gains it",
        ["Psychic Impetus"] = "the Aura's controller",
        ["Seismic Tutelage"] = "the +1/+1 counters on the attacking enchanted creature are doubled",
        ["Nettling Curse"] = "the enchanted creature's controller loses life",
        ["Thunderous Might"] = "the attacker, using the Aura controller's devotion to red",
        // AttackedPlayerRewardsInAGameTests copies firings and changes control before they resolve.
        ["Curse of Disturbance"] = "the Aura's controller, then their opponents still attacking the enchanted player",
        ["Curse of Opulence"] = "the Aura's controller, then their opponents still attacking the enchanted player",
        ["Curse of Verbosity"] = "the Aura's controller, then their opponents still attacking the enchanted player",
        ["Curse of Vitality"] = "the Aura's controller, then their opponents still attacking the enchanted player",
        // EventAmountTokensInAGameTests casts it on another player's creature and changes control after the hit.
        ["Pollenbright Wings"] = "the Aura's controller",
        // "you" / "an opponent": Curiosity's controller (CuriosityTests
        // .OnAnOpponentsCreature_YouAndAnOpponentAreCuriositysController, and
        // the real-game AuraSpellsInAGameTests Curiosity tests).
        ["Curiosity"] = "the Aura's controller",
        // BlockChangeInAGameTests plays the Aura on an opposing combatant (CR 109.5, 603.3a).
        ["Contaminated Bond"] = "the enchanted creature's controller loses life",
        ["Contempt"] = "the Aura and its attacking host return to their owners' hands",
        ["Favor of the Woods"] = "the Aura's controller gains life",
        ["Luminous Wake"] = "the Aura's controller gains life",
        ["Sinister Possession"] = "the enchanted creature's controller loses life",
        ["Venom"] = "the other creature in the combat pair is destroyed",
        ["Primal Cocoon"] = "the Aura's controller sacrifices it",
        // AnAurasSacrificeTriggerNamesTheCreaturesControllerOrTheDamagedPlayer separates the three (CR 608.2h).
        ["Funeral March"] = "the enchanted creature's last controller sacrifices",
        ["Destructive Urge"] = "the player dealt combat damage by the enchanted creature sacrifices",
        // Watched damage, tap and death triggers take "you" from the Aura (CR 109.5, 603.3a).
        ["Bequeathal"] = "the Aura's controller",
        ["Betrayal"] = "the Aura's controller",
        ["Keen Sense"] = "the Aura's controller",
        ["Necromantic Thirst"] = "the Aura's controller",
        ["Ophidian Eye"] = "the Aura's controller",
        ["Sleeper's Robe"] = "the Aura's controller",
        ["Elder Mastery"] = "the player dealt damage by the enchanted creature",
        ["Latulla's Orders"] = "the Aura's controller chooses a defending player's artifact",
        ["Sigil of Sleep"] = "the Aura's controller chooses a creature controlled by the player dealt damage",
        // The departure games change the Aura's controller and leave the host's controller in place.
        ["Dying Wail"] = "the player chosen by the Aura's controller",
        ["Elephant Guide"] = "the Aura's controller",
        ["Failed Conversion"] = "the Aura's controller",
        ["Griffin Guide"] = "the Aura's controller",
        ["Infectious Bloodlust"] = "the Aura's controller",
        ["Most Wanted"] = "the Aura's controller",
        ["Valor of the Worthy"] = "the Aura's controller",
        // "draw a card": the Aura's controller (StickyFingers_DiesTrigger_DrawsForTheAurasController).
        ["Sticky Fingers"] = "the Aura's controller",
        // "return that card to its owner's hand": the artifact's owner.
        ["Tezzeret's Touch"] = "the enchanted artifact's owner",
        // The same for a creature (AttachedDepartureReturnInAGameTests).
        ["Demonic Vigor"] = "the enchanted creature's owner",
        ["Squee's Embrace"] = "the enchanted creature's owner",
        // The watched-departure games separate the Aura's controller, the host's controller, and its owner.
        ["Bequeathal"] = "the Aura's controller",
        ["Creature Bond"] = "the enchanted creature's last controller",
        ["False Demise"] = "the Aura's controller",
        ["Fate Foretold"] = "the enchanted creature's last controller",
        ["Ferocity of the Hunt"] = "the enchanted creature's owner",
        ["Fool's Demise"] = "the Aura's controller",
        ["Fungal Fortitude"] = "the enchanted creature's owner",
        ["Impending Doom"] = "the enchanted creature's last controller",
        ["Minion's Return"] = "the Aura's controller",
        ["Shade's Form"] = "the Aura's controller",
        ["Unhallowed Pact"] = "the Aura's controller",
        ["Viridian Harvest"] = "the Aura's controller",
        // When the creature becomes a target, the ability belongs to the Aura's controller (CR 603.3a).
        ["Illusionary Armor"] = "the Aura's controller",
        ["Sleeping Potion"] = "the Aura's controller",
        ["Spectral Prison"] = "the Aura's controller",
        // BecomesTheTargetInAGameTests aims at an enchanted creature of another player (CR 109.5, 603.3a).
        ["Crystallization"] = "the enchanted creature is exiled",
        ["Spinal Graft"] = "the enchanted creature is destroyed",
        // WatchedTapHostInAGameTests changes the land's controller after the tap (CR 608.2h).
        ["Blight"] = "the land that became tapped",
        ["Chronic Flooding"] = "the tapped land's controller mills cards",
        ["Contaminated Ground"] = "the tapped land's controller loses life",
        ["Insolence"] = "the tapped creature's controller takes damage",
        ["Lust for War"] = "the tapped creature's controller takes damage",
        ["Psychic Venom"] = "the tapped land's controller takes damage",
        ["Spirit Shackle"] = "the creature that became tapped gets the counter",
        ["Spreading Algae"] = "the land that became tapped",
        // WatchedDamageCardsInAGameTests plays these with a host controlled by another player.
        ["Armadillo Cloak"] = "the Aura's controller gains the life",
        ["Soul Link"] = "the Aura's controller gains the life",
        ["Spirit Link"] = "the Aura's controller gains the life",
        ["Vampiric Link"] = "the Aura's controller gains the life",
        ["Cryoshatter"] = "the enchanted creature is destroyed",
        ["Mire Blight"] = "the enchanted creature is destroyed",
        ["Mortal Wound"] = "the enchanted creature is destroyed",
        ["Backfire"] = "the Aura's controller is hit and the enchanted creature's controller takes the reflected damage",
        ["Binding Agony"] = "the damaged creature's controller takes the reflected damage",
        ["Frozen Solid"] = "the enchanted creature is destroyed",
        ["Sleep Magic"] = "the Aura's controller sacrifices it",
        ["Spirit Loop"] = "the Aura's controller gains the life",
        ["Druid's Call"] = "the damaged creature's controller creates the tokens",
        ["Guilty Conscience"] = "the Aura deals damage to the enchanted creature",
        ["Ragged Veins"] = "the damaged creature's controller loses life",
        ["Spiteful Shadows"] = "the enchanted creature deals damage to its controller",
        ["Visions of Brutality"] = "the creature that dealt damage has its controller lose life",
        // "its controller adds": the land's controller, as printed (#4240).
        ["Fertile Ground"] = "the enchanted land's controller",
        ["Dawn's Reflection"] = "the enchanted land's controller",
        ["Market Festival"] = "the enchanted land's controller",
        ["Overgrowth"] = "the enchanted land's controller",
        ["Utopia Sprawl"] = "the enchanted land's controller",
        ["Wild Growth"] = "the enchanted land's controller",
        ["Wolfwillow Haven"] = "the enchanted land's controller",
    };

    private static readonly Regex OwnEnchantedTrigger = new(@"\bWhen(ever)? enchanted\b", RegexOptions.Compiled);

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void EveryAuraWithItsOwnEnchantedTrigger_IsReviewed()
    {
        var repo = new EmbeddedCardRepository();
        var found = ImplementedCardNames.All
            .Select(n => repo.GetByName(n))
            .Where(e => e != null && e.TypeLine?.Contains("Aura", StringComparison.Ordinal) == true)
            .Where(e => OwnEnchantedTrigger.IsMatch(OwnText(e!.OracleText ?? "")))
            .Select(e => e!.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        found.Should().BeEquivalentTo(Reviewed.Keys,
            "an Aura's own trigger says \"you\" for the Aura's controller (CR 109.5); review each new one against its factory");
    }

    /// <summary>Sticky Fingers on an opponent's creature: when that creature
    /// dies, the Aura's controller draws (CR 109.5).</summary>
    [Fact]
    public void StickyFingers_DiesTrigger_DrawsForTheAurasController()
    {
        var game = new Majik.TestSupport.TestGame();
        var bobsBear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Sticky Fingers");
        aura.AttachTo(bobsBear);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Forest", ZoneType.Library);

        var dies = aura.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Effects.OfType<Effect>().Any(e => e.Description.Contains("died", StringComparison.Ordinal)));
        foreach (var effect in dies.Effects) effect.Execute();

        game.Alice.Zones.Hand.GetCards().Should().HaveCount(1);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public async Task InfectiousBloodlustSearchesForItsCurrentController()
    {
        const string name = "Infectious Bloodlust";
        using var game = new TestGame(carol: new(), dave: new());
        var host = game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var copies = game.Players.Select(player => game.Place(player, name, ZoneType.Library)).ToArray();
        var found = copies.Single(card => card.Owner == game.Carol);

        game.AddMana(game.Alice, "1R");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        aura.ChangeController(game.Carol);
        game.Script(game.Carol).QueueYesNo(true);
        game.Script(game.Carol).QueueLibraryPick(cards =>
        {
            Assert.Same(found, Assert.Single(cards));
            return found;
        });

        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, found.Zone);
        Assert.All(copies.Where(card => card.Owner != game.Carol),
            card => Assert.Equal(ZoneType.Library, card.Zone));
    }

    /// <summary>The Aura's own words: quoted granted abilities and
    /// parenthesised reminder text removed.</summary>
    private static string OwnText(string oracle) =>
        Regex.Replace(Regex.Replace(oracle, "\"[^\"]*\"", ""), @"\([^)]*\)", "");
}
