using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may [cost]. If you do, ..." (CR 118.12, 608.2c): the payment is made once for each time the ability
/// resolves, by "you", and the instruction of another row happens as that row's game says; declined, neither happens.</summary>
internal sealed partial class MayPayInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers, times the dearest cost.
    private const int Payers = 24;
    private const string TapPrice = "you may tap an untapped artifact you control";
    private const string SacrificePrice = "you may sacrifice another creature or artifact";
    private const string SelfPrice = "you may sacrifice this creature";
    private const string EnchantmentReturn = "you may return an enchantment you control to its owner's hand";
    private const string CreatureReturn = "you may return another creature you control to its owner's hand";
    private const string IfYouDo = ". If you do, ";
    private const string EntryReturn = EnchantmentReturn + IfYouDo + "you gain 3 life";
    private const string AttackReturn = CreatureReturn + IfYouDo + "this creature can't be blocked this turn";
    private const string ControlPrice = "you may pay {1}{C}" + IfYouDo + GainControlInstructionGame.BorrowAndReady;
    private const string TokenPrice = "you may pay {2}" + IfYouDo + CreatureTokensInstructionGame.PaidBearer;

    internal override string Id => "may-pay";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        var instruction = Paid(words);
        if (LifePrice(words) > 0 && at is not RingTemptsEventGame)
            return "CR 118.12: the fixed life payment is proved on the completed Ring choice.";
        if (IsSacrifice(words) && at is WatchedDepartureEventGame or OwnerGraveyardDepartureEventGame or SacrificeEventGame)
            return "CR 603.2, 603.10a: paying for this trigger may cause another watched sacrifice or departure.";
        if (words == AttackReturn && at is FirstAttackEventGame)
            return "CR 508.3a: the return price is read for an attack of the source without a first-attack condition.";
        return Inner(instruction).Excludes(at, head, instruction);
    }

    internal override IReadOnlyList<string> Words =>
    [
        "you may pay {1}. If you do, draw a card",
        "you may pay 2 life. If you do, draw a card",
        "you may pay {1}{G}. If you do, you gain 3 life",
        "you may pay {2}. If you do, destroy target artifact",
        TapPrice + ". If you do, you gain 3 life",
        SacrificePrice + ". If you do, draw a card",
        SelfPrice + ". If you do, draw a card",
        SelfPrice + ". If you do, " + SearchInstructionGame.ColorlessCreature,
        TokenPrice,
        ControlPrice,
        ExileCreatedTokensEffectGame.PaidAttack,
        EntryReturn,
        AttackReturn,
    ];

    // CR 118.3, 701.21a: these product games offer the source of the cast or combat trigger as the payment.
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == EntryReturn ? at is SelfEntryEventGame ? at.Heads : []
        : words == AttackReturn ? at is SelfAttackEventGame ? at.Heads : []
        : words == ControlPrice ? at is SelfCastEventGame ? at.Heads : []
        : words == TokenPrice ? at is SelfEntryEventGame ? ["When this Equipment enters"] : []
        : IsSelf(words) && at is not (YourCastEventGame or SelfCombatDamageEventGame)
            ? [] : base.HeadsFor(at, words);

    private readonly PerGame<(Permanent[] Payers, TriggerInstructionGame Instruction)> _scenes = new();

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // Keep the inner fixture with this game. The product rows live for the whole test run.
        var instruction = Inner(Paid(words));
        var payers = LifePrice(words) > 0 ? Array.Empty<Permanent>() : words.StartsWith(TapPrice, StringComparison.Ordinal)
            ? Enumerable.Range(0, Payers).Select(i => TapNouns.Fodder(game, you, "artifact", i))
            : IsReturn(words) ? Enumerable.Range(0, Payers).Select(_ => (Permanent)game.Place(you,
                words == EntryReturn ? "Glorious Anthem" : "Grizzly Bears"))
            : IsSelf(words) ? new[] { source }
            : IsSacrifice(words) ? SacrificePriceFixture.Fund(game, you, "another creature or artifact", Payers)
            : Enumerable.Range(0, Payers).Select(_ => (Permanent)game.Place(you,
                Land(words[..words.IndexOf(IfYouDo, StringComparison.Ordinal)])));
        _scenes[game] = ([.. payers], instruction);
        instruction.Arrange(game, you, source, head, Paid(words));
    }

    // The basic land of the price's colour; a price with none is paid with any.
    private static string Land(string price) =>
        price.Contains("{C}", StringComparison.Ordinal) ? "Wastes"
        : price.Contains("{W}", StringComparison.Ordinal) ? "Plains"
        : price.Contains("{U}", StringComparison.Ordinal) ? "Island"
        : price.Contains("{B}", StringComparison.Ordinal) ? "Swamp"
        : price.Contains("{R}", StringComparison.Ordinal) ? "Mountain" : "Forest";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        Assert.True(_scenes.Remove(game, out var scene));
        var taps = words.StartsWith(TapPrice, StringComparison.Ordinal);
        // The event fixture can supply an eligible source, including an attached Equipment (CR 118.3).
        Permanent[] payers = taps && source.Zone == ZoneType.Battlefield && source.Controller == you && source.HasType(CardType.Artifact)
            ? [.. scene.Payers, source]
            : scene.Payers;
        var tapped = payers.Count(p => p.IsTapped);
        var self = IsSelf(words);
        var sacrifices = self || IsSacrifice(words);
        var absent = sacrifices ? payers.Count(p => !p.IsPresentOnBattlefield) : 0;
        var life = LifePrice(words);
        var lifeBefore = you.LifeTotal;
        var returns = IsReturn(words);
        var offeredSource = false;
        if (words == AttackReturn)
            game.Script(you).QueueChoice(candidates =>
            {
                offeredSource |= candidates.Contains(source);
                return [.. candidates.Where(candidate => candidate is Permanent permanent && payers.Contains(permanent)).Take(1)];
            });
        var price = life > 0 ? life : taps || sacrifices || returns ? 1
            : ManaCost.Parse(words["you may pay ".Length..words.IndexOf(IfYouDo, StringComparison.Ordinal)]).CheapestTotal;
        var inner = scene.Instruction.Watch(game, you, source, Paid(words));
        return times =>
        {
            Assert.False(offeredSource, "CR 109.2: the source is excluded by 'another'");
            // CR 113.7a, 118.3: the trigger still resolves if its source left, but has no source to sacrifice.
            if (self) times = Math.Min(1 - absent, times);
            if (sacrifices) Assert.Equal(absent + times, payers.Count(p => !p.IsPresentOnBattlefield));
            else if (returns) Assert.Equal(times, payers.Count(p => p.Zone == ZoneType.Hand));
            else if (life > 0) Assert.Equal(lifeBefore - times * price, you.LifeTotal);
            else Assert.Equal(tapped + times * price, payers.Count(p => p.IsTapped));
            inner(times);
        };
    }

    internal override Task Finish(TestGame game, Player you) => ExileCreatedTokensEffectGame.FinishWaiting(game, you);

    [GeneratedRegex(@"^you may pay (?<life>\d+) life\.")]
    private static partial Regex PaidLife();

    private static int LifePrice(string words) =>
        PaidLife().Match(words) is { Success: true } price ? int.Parse(price.Groups["life"].Value, CultureInfo.InvariantCulture) : 0;

    private static bool IsReturn(string words) => words is EntryReturn or AttackReturn;

    private static bool IsSacrifice(string words) => words.StartsWith(SacrificePrice, StringComparison.Ordinal);

    private static bool IsSelf(string words) => words.StartsWith(SelfPrice, StringComparison.Ordinal)
        || words.StartsWith("you may sacrifice it" + IfYouDo, StringComparison.Ordinal);

    private static string Paid(string words) => words[(words.IndexOf(IfYouDo, StringComparison.Ordinal) + IfYouDo.Length)..];

    private static TriggerInstructionGame Inner(string words) =>
        GainControlInstructionGame.Reads(words) ? new GainControlInstructionGame()
        : DiscardInstructionGame.Read(words) is not null ? new PlayersDiscardInstructionGame()
        : words.StartsWith("draw", StringComparison.Ordinal) ? new DrawInstructionGame()
        : words.StartsWith("destroy", StringComparison.Ordinal) ? new DestroyTargetInstructionGame()
        : words.StartsWith("search", StringComparison.Ordinal) ? new SearchInstructionGame()
        : words == JoinedInstructionGame.CounterThenDraw ? new JoinedInstructionGame()
        : words.StartsWith("create a token that's a copy", StringComparison.Ordinal) ? new TokenCopyInstructionGame()
        : words.StartsWith("create", StringComparison.Ordinal) ? new CreatureTokensInstructionGame()
        : words == "this creature can't be blocked this turn" ? new RestrictCombatGame()
        : new GainLifeInstructionGame();
}
