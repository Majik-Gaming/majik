using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Expected destinations from the printed lines and rulings (CR 614.9, 616.1).</summary>
[Trait("Category", "Guard")]
[OwnCardRows("where each card redirects damage and which near misses stay put, from the printed words")]
public sealed class DamageRedirectTableInAGameTests
{
    // The same board as TurnDamageTableInAGameTests: A, B, D are Alice, Bob, Dave; Dave's r (blocked),
    // f and t (unblocked) attack Alice. s is the card under test, h is Bob's host, q his other creature.
    // A hit r>A:c=h is combat damage to Alice that arrives at h. A '+' joins hits in one event.
    // Setup: stack spells first; put, attach or equip a standing source; queue targets and resolution choices.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Aegis of Honor", "spells", "r>A:c=A bolt>B:n=B bolt>A:n=D lava>A:n=A")]
    [InlineData("Beacon of Destiny", "pile:r", "f>A:c=A r>v:c=v r>A:n=s r>A:c=A")]
    [InlineData("Empyrial Archangel", "put", "r>A:c=s bolt>A:n=s r>v:c=v r>B:c=B")]
    [InlineData("General's Regalia", "v pile:r", "f>A:c=A r>m:c=m r>A:n=v r>A:c=A")]
    [InlineData("Gideon's Sacrifice", "pile:w", "r>A:c=w r>v:c=w bolt>m:n=w r>h:c=h r>B:c=B")]
    [InlineData("Glarecaster", "B", "r>v:c=v r>A:n=B+f>s:n=B+t>A:n=B r>A:n=A r>s:n=s")]
    [InlineData("Jade Monolith", "h pile:r", "f>h:c=h r>q:c=q r>h:n=A r>h:c=h")]
    [InlineData("Kjeldoran Royal Guard", "", "f>A:c=s t>A:c=s f>A:n=A r>A:c=A f>v:c=v")]
    [InlineData("Kor Chant", "v h pile:r", "r>v:c=h r>v:n=h f>v:c=v r>m:c=m")]
    [InlineData("Kor Dirge", "v h pile:r", "r>v:c=h r>v:n=h f>v:c=v r>m:c=m")]
    [InlineData("Martyrs of Korlis", "put", "k>A:n=A m>A:n=s m>B:n=B m>v:n=v tap m>A:n=A")]
    [InlineData("Mirror Strike", "f", "f>A:c=D f>A:n=A t>A:c=A f>v:c=v f>B:c=B")]
    [InlineData("Mirrorwood Treefolk", "B", "r>A:c=A r>s:n=B f>s:c=s")]
    [InlineData("Opal-Eye, Konda's Yojimbo", "pile:r", "f>A:c=A r>B:n=s+r>v:n=s r>A:c=A")]
    [InlineData("Oracle's Attendants", "h pile:r", "r>h:c=s r>h:n=s f>h:c=h r>q:n=q")]
    [InlineData("Palisade Giant", "put", "r>A:c=s r>v:c=s bolt>w:n=s r>s:c=s r>h:c=h r>B:c=B")]
    [InlineData("Pariah", "attach:h", "r>A:c=h bolt>A:n=h r>v:c=v r>B:c=B detach r>A:c=A")]
    [InlineData("Pariah's Shield", "attach:h", "r>A:c=h bolt>A:n=h r>v:c=v r>B:c=B detach r>A:c=A")]
    [InlineData("Protector of the Crown", "put", "r>A:c=s bolt>A:n=s r>v:c=v r>B:c=B")]
    [InlineData("Reflect Damage", "pile:r", "f>A:c=A r>A:n=D+r>v:n=D r>A:n=A")]
    [InlineData("Reverberation", "spells lava", "bolt>A:n=A r>A:c=A other>A:n=A lava>A:n=D lava>v:n=D")]
    [InlineData("Shield Dancer", "r", "r>s:n=s f>s:c=s r>v:c=v r>s:c=r r>s:c=s")]
    [InlineData("Shimian Night Stalker", "f", "f>A:c=s f>A:n=s t>A:c=A f>v:c=v f>B:c=B")]
    [InlineData("Soltari Guerrillas", "h", "s>A:c=A s>B:n=B r>B:c=B s>B:c=h s>D:c=D")]
    [InlineData("Treacherous Link", "attach:h", "r>h:c=B bolt>h:n=B r>q:c=q r>B:c=B detach r>h:c=h")]
    [InlineData("Turn the Tables", "f", "r>A:c=f t>A:c=f r>A:n=A r>v:c=v r>B:c=B")]
    [InlineData("Veteran Bodyguard", "put", "f>A:c=s t>A:n=s r>A:c=A k>A:n=A f>B:c=B f>v:c=v tap f>A:c=A")]
    public async Task EachCardSendsDamageWhereItsWordsSay(string name, string setup, string hits)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        using var scope = game.Game.EnterScope();
        var (alice, bob, dave) = (game.Alice, game.Bob, game.Players[^1]);
        foreach (var player in game.Players) player.SetLifeTotal(100);
        var board = new Dictionary<string, object> { ["A"] = alice, ["B"] = bob, ["D"] = dave };
        foreach (var (key, owner, card) in new[]
        {
            ("v", alice, "Elite Vanguard"), ("m", alice, "Myr Enforcer"), ("r", dave, "Hill Giant"),
            ("f", dave, "Air Elemental"), ("t", dave, "Colossal Dreadmaw"), ("k", dave, "Drudge Skeletons"),
            ("h", bob, "Wall of Stone"), ("q", bob, "Grizzly Bears"),
        })
            board[key] = game.Place(owner, card);
        board["w"] = game.Place(alice, new Planeswalker("Defending walker", "", 50));
        board["bolt"] = game.Place(dave, "Lightning Bolt", ZoneType.Graveyard);

        var spells = new Dictionary<string, Spell>();
        var words = setup.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Contains("spells"))
        {
            game.SetTurn(dave);
            await StackSpell("lava", "Lava Spike", alice);
            if (words.Contains("lava"))
            {
                SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spells["lava"], dave);
                spells["other"] = Assert.IsType<Spell>(game.Services.Stack.Top);
                board["other"] = spells["other"].Card;
            }
            await StackSpell("bolt", "Lightning Bolt", alice);
        }
        game.SetTurn(dave, StepStateType.DeclareBlockers);
        LiveAttack.Declare(dave, alice, Body("r"), Body("f"), Body("t"));
        LiveAttack.Block(Body("v"), Body("r"));

        var script = game.Script(alice);
        var cardUnderTest = game.Place(alice, name, ZoneType.Hand);
        foreach (var word in words)
        {
            if (word is "put" or "spells" || word.StartsWith("attach:", StringComparison.Ordinal)) continue;
            if (word.StartsWith("pile:", StringComparison.Ordinal)) script.QueueFromPile((ICard)board[word[5..]]);
            else if (spells.TryGetValue(word, out var spell)) script.QueueTargets([spell]);
            else script.QueueTargetChoice(request =>
            {
                if (name is "Kor Chant" or "Kor Dirge")
                {
                    if (word == "v") Assert.DoesNotContain(board["h"], request.LegalCandidates);
                    if (word == "h") Assert.DoesNotContain(board["v"], request.LegalCandidates);
                }
                if (name == "Mirror Strike") Assert.DoesNotContain(board["r"], request.LegalCandidates);
                if (name is "Mirror Strike" or "Shimian Night Stalker" or "Shield Dancer" or "Turn the Tables")
                    Assert.DoesNotContain(board["k"], request.LegalCandidates);
                if (name == "General's Regalia") Assert.DoesNotContain(board["h"], request.LegalCandidates);
                return [board[word]];
            });
        }
        game.AddMana(alice, "20WWWWWUUUUUBBBBBRRRRRGGGGG");
        if (CurrentCharacteristics.HasType(cardUnderTest, CardType.Instant))
            Assert.True(await game.CastAsync(alice, cardUnderTest), name);
        else
        {
            game.MoveOntoBattlefield(alice, cardUnderTest);
            var permanent = (Permanent)cardUnderTest;
            permanent.ClearSummoningSickness();
            board["s"] = permanent;
            if (words is [var attach] && attach.StartsWith("attach:", StringComparison.Ordinal))
                permanent.AttachTo(Body(attach[7..]));
            else if (!words.Contains("put"))
                Assert.True(await game.ActivateAsync(alice, Assert.Single(permanent.Abilities.OfType<ActivatedAbility>(),
                    ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.RedirectDamage })), name);
        }

        if (spells.Count == 0) await game.ResolveAsync();
        else await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(alice));

        var context = ResolutionContext.For(dave, null, game.Context(), null);
        foreach (var packet in hits.Split(' '))
        {
            if (packet == "tap") { Body("s").Tap(); continue; }
            if (packet == "detach") { Body("s").Unattach(); continue; }
            var parts = packet.Split('+').Select(hit => hit.Split('>', ':', '=')).ToArray();
            using var source = DamageSourceScope.Enter(spells.GetValueOrDefault(parts[0][0]));
            var results = parts is [[var from, var to, "c", _]]
                ? [DamageFunnel.DealWithResult(board[to], 1, (Card)board[from], combat: true)]
                : await DamageFunnel.DealTogetherAsync(
                    [.. parts.Select(hit => new DamageToDeal(board[hit[1]], 1, (Card)board[hit[0]]))], context);
            for (var i = 0; i < parts.Length; i++)
            {
                var destination = parts[i][3];
                var expected = board[destination];
                Assert.True(results[i].Amount == 1 && ReferenceEquals(expected, results[i].Recipient),
                    $"{name}: {packet}, hit {i + 1}, expected {destination}, was {results[i].Amount} damage to " +
                    board.FirstOrDefault(entry => ReferenceEquals(entry.Value, results[i].Recipient)).Key);
            }
        }

        Permanent Body(string key) => (Permanent)board[key];
        async Task StackSpell(string key, string title, object target)
        {
            var card = game.Place(dave, title, ZoneType.Hand);
            board[key] = card;
            spells[key] = await CannotBeCounteredGames.Cast(game, dave, card, "R", target);
        }
    }
}
