using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #3683 — auto-pay never uses a mana ability whose cost sacrifices or
/// discards, so "can auto-pay pay this?" (<c>TryAutoSelectSources</c>,
/// <c>CanAfford</c>) is the wrong question for an offer or a refusal: a cost
/// only a Treasure can pay must still be offered, and the player names the
/// Treasure. Every engine call site of the affordability helpers is listed
/// here with its role; a new call site fails this test until it is
/// classified, and an offer or refusal check must use an any-source helper
/// (<c>ManaAvailability.CanPayWithAnySource</c>, <c>CanProduce</c>,
/// <c>TrySelectSourcesAllowing</c>).
/// </summary>
[Trait("Category", "Guard")]
public sealed class ManaAffordabilityCallSiteGuardTests
{
    private const string AutoPay = "auto-pay: choosing sources for an empty answer, or the prompt's AutoPayAvailable flag";
    private const string AnySource = "offer or refusal: may any source pay (the player names a sacrifice source)";
    private const string ManualOnLimit = "cast offer or declaration: a remote seat may still plan its own mana payment after the search limit";
    private const string ProvedOnly = "a positive recommendation needs a witness; on cutoff, skip it or discard the estimate";
    private const string BotNames = "bot: names a source made to be spent for mana";

    private static readonly Dictionary<(string File, string Call), (int Count, string Role)> Expected = new()
    {
        [("Majik.Core/Costs/ManaPaymentOptions.cs", "TryAutoSelectSources")] = (3, AutoPay),      // stand-alone options, the no-life check, and cost notes
        [("Majik.Core/Payments/PaymentRequest.cs", "TryAutoSelectSources")] = (1, AutoPay),        // an empty answer that names Phyrexian pips to pay with life (#3885)
        [("Majik.Core/Players/Agents/BotLifePolicy.cs", "TryAutoSelectSources")] = (1, AutoPay),  // #3885: the Phyrexian life the bot's payment would need
        [("Majik.Core/Players/Agents/BotManaPolicy.cs", "SelectSourcesAllowing")] = (1, BotNames), // names consumable sources after auto-pay declines
        [("Majik.Core/Players/Agents/OutsideCardPolicy.cs", "CanAfford")] = (1, ProvedOnly),       // which card from outside the game the bot could cast now; a cutoff only ranks it lower
        [("Majik.Core/Players/Agents/SearchWorth.cs", "CanPayWithAnySource")] = (1, ProvedOnly),   // reserve Clues for a needed draw when the bot can pay for the activation now
        [("Majik.Core/Players/Agents/HeuristicBotAgent.cs", "TryAutoSelectSources")] = (1, AutoPay), // choose sources that can supply more than one pip
        [("Majik.Core/Players/Agents/CastJudge.cs", "CanAutoPay")] = (1, AutoPay),                 // whether one automatic budget can fund a grant and the follow-up cast
        [("Majik.Core/Players/Agents/LandPlayPreference.cs", "CanPayWithAnySource")] = (5, AnySource + " / " + ProvedOnly), // compare the entry price and the spells payable before and after a proposed land play; the two in NeedsManaBeforeReturn are ProvedOnly: a spell payable only with the land that the entry price returns
        [("Majik.Core/Players/Agents/PaymentOfferPolicy.cs", "CanPayWithAnySource")] = (2, ProvedOnly), // Can the bot pay for a card in hand, alone and together with the offer?
        [("Majik.Core/Players/Agents/TreasureExileActivationPolicy.cs", "CanPayWithAnySource")] = (3, ProvedOnly), // What can the bot still cast after the chosen Treasure is gone, or after an attacker it could tap for mana has attacked?
        [("Majik.Core/Players/Agents/BotPolicies/PriceBranchValue.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // a bot needs a payable branch and a proved budget
        [("Majik.Core/Players/Agents/BotPolicies/WaitForRaid.cs", "CanAfford")] = (2, ProvedOnly), // Can the bot pay for a waiting creature, alone and together with another? A cutoff only holds the other until after combat
        [("Majik.Core/Players/Agents/WardPricePolicy.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // Can the bot pay a ward beside the spell it aims?
        [("Majik.Core/Players/Agents/GroupDamageWorth.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // Can the bot pay for all the activations of group damage that gain something together?
        [("Majik.Core/Players/Agents/EndStepActivationWorth.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // Can the bot pay for every repetition of a boost that wins the combat only together?
        [("Majik.Core/Players/Agents/BotPolicies/HoldPayableCounter.cs", "CanPayWithAnySource")] = (1, AnySource), // Could the target's controller pay using visible sources?
        [("Majik.Core/Players/Agents/CopyActivationPolicy.cs", "CanAutoPay")] = (1, AutoPay),     // whether the bot pays for a copy without its source's own mana; no offer or refusal
        [("Majik.Core/Costs/ManaPaymentOptions.cs", "TrySelectSourcesAllowing")] = (4, AnySource), // #3916: why auto-pay is unavailable (a sacrifice source, the last life #4023, restricted mana, the source the cost spends)
        [("Majik.Core/Costs/ManaPaymentCostedSources.cs", "TryAutoSelectSources")] = (1, AutoPay),          // #4023: does auto-pay decline only for the last life?
        [("Majik.Core/Costs/ManaPaymentCostedSources.cs", "TrySelectSourcesAllowing")] = (1, AnySource),   // #4023: ... and do the last-life sources pay?
        [("Majik.Core/Game/Casting/AnnounceChoices.cs", "CanPayWithAnySource")] = (2, ProvedOnly),  // #3923: does mana alone pay a convoke announcement, listed first; the largest X suggested for a spell with X targets
        [("Majik.Core/Game/Casting/AnnounceChoices.cs", "CanPayOrAnnounceManually")] = (1, ManualOnLimit), // escalate pre-check
        [("Majik.Core/Game/Casting/ActivateManaAbilities.cs", "CanPayWithAnySource")] = (1, AnySource), // #3923: which remainder of convoke the mana pays
        [("Majik.Core/Game/Casting/ActivateManaAbilities.cs", "CanPayOrAnnounceManually")] = (1, ManualOnLimit), // shared cast offer, target quote, and cost check
        [("Majik.Core/Game/Casting/Assist.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // how much one helper could contribute
        [("Majik.Core/Game/Casting/Assist.cs", "CanPayOrAnnounceManually")] = (1, ManualOnLimit), // how much the caster can cover beside that help
        [("Majik.Core/Costs/TotalCostPayments.cs", "CanPayWithAnySource")] = (1, AnySource),       // #5985: the one question PartPaymentSearch asks the resolver, for the offer and a bot's answer
        [("Majik.Core/Game/Casting/SuspendFromHand.cs", "CanPayWithAnySource")] = (1, AnySource),  // #4604: suspend's cost, for the offer and the action alike (CR 702.62a)
        [("Majik.Core/Payments/ManaAvailability.cs", "CanPayWithAnySource")] = (1, ManualOnLimit), // shared cast pre-check
        [("Majik.Core/Payments/Payment.Preferred.cs", "TryAutoSelectSources")] = (1, AutoPay),     // refine an existing proposal for what the spell counts
        [("Majik.Core/Payments/Payment.cs", "TryAutoSelectSources")] = (1, AutoPay),               // the engine's proposal (Payment.Propose), for every payment prompt
        [("Majik.Core/Primitives/ResolutionPayment.cs", "CanPayWithAnySource")] = (1, AnySource),   // a variable payment amount can use a named sacrifice source (CR 118.3, 605.3a)
        [("Majik.Core/Definitions/Effects/CumulativeUpkeep.cs", "CanPayWithAnySource")] = (1, AnySource), // offer only age-counter price choices with a payable continuation
        [("Majik.Core/Payments/Payment.cs", "CanPayWithAnySource")] = (1, AnySource),              // Payment.IsPayable: may any source pay (every offer and refusal of a payment that is not a cast: activation, attack tax, resolution; #4600)
        [("Majik.Bot/BotPlayerAgent.cs", "CanAutoPay")] = (3, AutoPay),                      // token pick; the X it can pay; a Phyrexian cost its sources cannot pay (#3885)
        [("Majik.Bot/BotPlayerAgent.cs", "SelectSourcesAllowing")] = (4, BotNames),          // token pick; the X it can pay; the sources beside one that becomes a creature
        [("Majik.Core.Api/RemoteAgent.cs", "CanPayWithAnySource")] = (1, ProvedOnly), // the largest X the player can pay
    };

    private static readonly Regex Call = new(
        @"\b(TryAutoSelectSources|CanAfford|CanProduce|CanPayWithAnySource|CanPayOrAnnounceManually|TrySelectSourcesAllowing|CanAutoPay|SelectSourcesAllowing)\(");

    [Fact]
    public void EveryAffordabilityCallSite_IsClassified()
    {
        var root = RepoRoot();
        var found = new Dictionary<(string, string), int>();
        foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot" })
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
                foreach (var line in File.ReadLines(path))
                {
                    var code = line.TrimStart();
                    if (code.StartsWith("//")) continue;
                    var declaration = Regex.IsMatch(code, @"^(public|private|internal|protected)\b");
                    var body = code.IndexOf("=>", StringComparison.Ordinal);
                    foreach (Match m in Call.Matches(code))
                    {
                        if (declaration && (body < 0 || m.Index < body)) continue;
                        var call = m.Groups[1].Value;
                        if (rel.EndsWith("/ManaPaymentResolver.cs") && call != "CanPayWithAnySource") continue;
                        var key = (rel, call);
                        found[key] = found.GetValueOrDefault(key) + 1;
                    }
                }
            }
        }

        found.Should().BeEquivalentTo(Expected.ToDictionary(e => e.Key, e => e.Value.Count),
            "each call of an affordability helper is either auto-pay or an any-source offer/refusal check; classify a new one here");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output");
    }
}
