using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What each card stops and what it lets through, written down by hand from its printed words. The family's board
/// reckons with the matcher itself, so a mistake in the matcher shows only here (CR 611.2c, 615.1).</summary>
[Trait("Category", "Guard")]
[OwnCardRows("which hits each card stops and which it lets through, written by hand from the printed words")]
public sealed class TurnDamageTableInAGameTests
{
    // Dave attacks Alice with a red Hill Giant (blocked by the Vanguard), a blue flier and a green trampler (both unblocked).
    // Keys: v Elite Vanguard (white Human), m Myr Enforcer (artifact creature), w a planeswalker, all Alice's;
    // r Hill Giant, f Air Elemental, t Colossal Dreadmaw, k Drudge Skeletons (black, at home), all Dave's;
    // b Grizzly Bears, Bob's; A, B, D the players; s the card itself; bolt a red instant of Dave's.
    // "-r>A:c" is combat damage prevented, "+r>A:n" noncombat damage dealt.
    [Theory]
    [InlineData("Al-abara's Carpet", "", "-r>A:c -t>A:n +f>A:c +k>A:n +r>v:c +r>w:c +bolt>A:n")]
    [InlineData("Auriok Replica", "pile:r", "-r>A:c -r>A:n +r>v:c +r>B:n +f>A:c")]
    [InlineData("Azorius Ploy", "r v", "-r>A:c -r>v:c -f>v:c +v>r:c +r>A:n +f>v:n +f>A:c")]
    [InlineData("Benalish Missionary", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Burrenton Forge-Tender", "pile:r", "-r>A:c -r>B:n -r>v:c +k>A:n +v>r:c")]
    [InlineData("Chameleon Blur", "", "-r>A:c -v>D:n -b>A:n +r>v:c +r>w:c +bolt>A:n")]
    [InlineData("Commencement of Festivities", "", "-r>A:c -v>D:c +r>A:n +r>v:c +r>w:c")]
    [InlineData("Defend the Hearth", "", "-r>A:c -v>D:c +r>A:n +r>v:c +r>w:c")]
    [InlineData("Eerie Interference", "", "-r>A:c -b>v:n -v>m:n +r>w:c +v>r:c +r>B:n +bolt>A:n +bolt>v:n")]
    [InlineData("Endure", "", "-r>A:c -bolt>A:n -r>v:c -r>w:c -bolt>m:n +v>r:c +r>B:n")]
    [InlineData("Ethereal Haze", "", "-r>A:c -b>D:n -v>r:c -k>w:n +bolt>A:n +bolt>v:n")]
    [InlineData("Ethersworn Shieldmage", "enter", "-r>m:c -bolt>m:n -r>s:n +r>v:c +r>A:c +r>w:n")]
    [InlineData("Fend Off", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Forfend", "", "-r>v:c -bolt>r:n -v>r:c +r>A:c +r>w:n")]
    [InlineData("Godtoucher", "t", "-v>t:c -bolt>t:n +t>v:c +v>r:c")]
    [InlineData("Harmless Assault", "", "-r>v:c -f>A:c -t>w:c +v>r:c +r>A:n +k>A:c")]
    [InlineData("Harvestguard Alseids", "enter v", "-r>v:c -bolt>v:n +v>r:c +r>m:c +r>s:c")]
    [InlineData("Haze Frog", "enter", "-r>A:c -v>r:c -k>s:c +s>r:c +r>A:n +bolt>A:n")]
    [InlineData("Hindervines", "", "-r>A:c -v>r:c +t>A:c +r>A:n")]
    [InlineData("Horn of Deafening", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Hunter's Ambush", "", "-r>A:c -v>r:c -m>r:c +t>A:c +b>A:c +r>A:n")]
    [InlineData("Indestructible Aura", "v", "-r>v:c -bolt>v:n +v>r:c +r>m:c")]
    [InlineData("Lady Evangela", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Luminesce", "", "-r>A:c -k>B:n -bolt>A:n +f>A:c +v>r:c +t>A:n")]
    [InlineData("Moonlight Geist", "", "-r>s:c -s>r:c -s>D:c +r>s:n +s>D:n +r>v:c")]
    [InlineData("Pay No Heed", "pile:r", "-r>A:c -r>B:n -r>v:c +v>r:c +f>A:c +bolt>A:n")]
    [InlineData("Prahv, Spires of Order", "pile:f", "-f>A:c -f>B:n +r>A:c +v>f:c")]
    [InlineData("Radiant Kavu", "", "-f>A:c -k>A:c +f>A:n +r>A:c +t>A:c +v>f:c")]
    [InlineData("Redeem", "v+r", "-r>v:c -bolt>r:n +r>m:c +r>A:c")]
    [InlineData("Repel the Abominable", "", "-r>A:c -bolt>A:n -m>r:n +v>r:c +v>r:n")]
    [InlineData("Resistance Fighter", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Safe Passage", "", "-r>A:c -bolt>A:n -r>v:c +r>w:c +v>r:c +r>B:n")]
    [InlineData("Safeguard", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Scarecrow", "", "-f>A:c -f>A:n +f>v:c +r>A:c +f>B:n")]
    [InlineData("Serene Sunset", "x2 r+t", "-r>v:c -t>A:c +t>A:n +f>A:c +v>r:c")]
    [InlineData("Shielded Passage", "v", "-r>v:c -bolt>v:n +v>r:c +r>m:c")]
    [InlineData("Snag", "", "-f>A:c -t>v:c +r>v:c +r>A:c +v>r:c +k>A:c +f>A:n")]
    [InlineData("Songstitcher", "f", "-f>A:c -f>v:c +f>A:n +r>A:c")]
    [InlineData("Soratami Cloud Chariot", "v", "-r>v:c -v>r:c +r>v:n +v>r:n +r>m:c")]
    [InlineData("Soul Parry", "r+f", "-r>v:c -f>A:n +t>A:c +v>r:c")]
    [InlineData("Stonewise Fortifier", "r", "-r>s:c -r>s:n +f>s:c +r>v:c +s>r:c +bolt>s:n")]
    [InlineData("Tanglesap", "", "-r>A:c -f>A:c -v>r:c +t>A:c +r>A:n")]
    [InlineData("Terrifying Presence", "v", "-r>A:c -f>A:c -m>r:c +v>r:c +r>A:n")]
    [InlineData("Thwart the Enemy", "", "-r>A:c -r>B:n -b>D:n +v>r:c +m>B:n +bolt>A:n")]
    [InlineData("Trained Pronghorn", "", "-r>s:c -bolt>s:n +s>r:c +r>v:c")]
    [InlineData("Urborg Phantom", "", "-r>s:c -s>r:c -s>D:c +r>s:n +s>D:n +r>v:c")]
    [InlineData("Vine Snare", "", "-r>A:c -f>A:c -v>r:c +t>A:c +r>A:n")]
    [InlineData("Warning", "r", "-r>v:c -r>A:c +r>A:n +v>r:c +f>A:c")]
    [InlineData("Wellgabber Apothecary", "u", "-r>u:c -bolt>u:n +u>r:c +r>v:c")]
    [InlineData("Divine Light", "main", "-r>v:c -bolt>m:n +r>A:c +r>w:n +v>r:c")]
    public async Task EachCardStopsWhatItsWordsName(string name, string how, string hits)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var (alice, bob, dave) = (game.Alice, game.Bob, game.Players[^1]);
        var board = new Dictionary<string, object> { ["A"] = alice, ["B"] = bob, ["D"] = dave };
        foreach (var player in game.Players) player.SetLifeTotal(100);
        foreach (var (key, owner, card) in new[]
        {
            ("v", alice, "Elite Vanguard"), ("m", alice, "Myr Enforcer"), ("u", alice, "Merfolk Looter"), ("r", dave, "Hill Giant"),
            ("f", dave, "Air Elemental"), ("t", dave, "Colossal Dreadmaw"), ("k", dave, "Drudge Skeletons"), ("b", bob, "Grizzly Bears"),
        })
        {
            var permanent = (Permanent)game.Place(owner, card);
            permanent.ClearSummoningSickness();
            board[key] = permanent;
        }
        board["w"] = game.Place(alice, new Planeswalker("Defending walker", "", 50));
        ((Permanent)board["u"]).Tap();
        Majik.Core.Services.CountersService.Add((Permanent)board["t"], Majik.Core.Counters.CounterType.PlusOnePlusOne);
        if (how == "main") game.SetTurn(alice);
        else game.SetTurn(dave, StepStateType.DeclareBlockers);
        LiveAttack.Declare(dave, alice, (Permanent)board["r"], (Permanent)board["f"], (Permanent)board["t"]);
        LiveAttack.Block((Permanent)board["v"], (Permanent)board["r"]);

        var script = game.Script(alice);
        var words = how.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var word in words)
        {
            if (word is "enter" or "main") continue;
            if (word.StartsWith("pile:", StringComparison.Ordinal)) script.QueueFromPile((ICard)board[word[5..]]);
            else if (word[0] == 'x') script.QueueX(word[1] - '0');
            else script.QueueTargets([.. word.Split('+').Select(key => board[key])]);
        }

        game.AddMana(alice, "20WWWWWUUUUUBBBBBRRRRRGGGGG");
        if (words is ["enter", ..]) board["s"] = await game.EnterAsync(alice, name);
        else
        {
            var spell = game.Place(alice, name, ZoneType.Hand);
            if (CurrentCharacteristics.HasType(spell, Majik.Core.Cards.Types.CardType.Instant) || how == "main")
                Assert.True(await game.CastAsync(alice, spell));
            else
            {
                game.MoveOntoBattlefield(alice, spell);
                ((Permanent)spell).ClearSummoningSickness();
                game.Place(alice, "Wastes", ZoneType.Hand);
                board["s"] = spell;
                Assert.True(await game.ActivateAsync(alice, Assert.Single(spell.Abilities.OfType<ActivatedAbility>(),
                    ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.PreventAllDamageThisTurn })));
            }
        }
        await game.ResolveAsync();

        using var scope = game.Game.EnterScope();
        var bolt = game.Place(dave, "Lightning Bolt", ZoneType.Graveyard);
        foreach (var hit in hits.Split(' '))
        {
            var (from, to) = (hit[1..hit.IndexOf('>')], hit[(hit.IndexOf('>') + 1)..hit.IndexOf(':')]);
            var source = from == "bolt" ? bolt : (Card)board[from];
            Assert.True((hit[0] == '+' ? 1 : 0) == DamageFunnel.Deal(board[to], 1, source, combat: hit[^1] == 'c'), $"{name}: {hit}");
        }
    }
}
