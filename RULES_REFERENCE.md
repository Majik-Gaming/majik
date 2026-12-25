# Comprehensive Rules index

The Magic: The Gathering Comprehensive Rules (**2026-11-06**) decide every game-logic question in Majik. Code and reviews cite rule numbers (for example `Rule 704.5j`).

**The rules text is not redistributed in this repository.** It is the copyrighted work of Wizards of the Coast LLC. Download it from <https://magic.wizards.com/en/rules> and, optionally, place it at `MagicCompRules.txt` in the repository root (gitignored).

Run `python tools/check-rules.py` to check the published edition. When it changes, [compare the numbers](scripts/codemod/README.md#rules-2026) and [refresh the rules map](Majik.Core.Api.Tests/RulesMap/README.md).

This page is only an index of the most-touched rules, in our own words. Read the rule itself before relying on it.

| Rule | Subject |
|---|---|
| 103 | Starting the game. The first player of a two-player game skips their first draw step (103.8a). |
| 117 | Priority. State-based actions and then waiting triggered abilities come before a player receives priority (117.5). When all players pass in succession, the top of the stack resolves, or the step ends if the stack is empty (117.4). |
| 400 | Zones. An object that changes zones becomes a new object (400.7). |
| 401-406 | Library, hand, battlefield, graveyard, stack, exile. |
| 500 | Turn structure; extra turns, phases and steps (500.7-500.9). |
| 501-504 | Beginning phase: untap, upkeep, draw. |
| 505 | Main phase. |
| 506-511 | Combat: beginning of combat, declare attackers, declare blockers, combat damage, end of combat. |
| 512-514 | Ending phase: end step, cleanup. |
| 601 | Casting spells. |
| 602, 605, 606 | Activated, mana and loyalty abilities. |
| 603 | Triggered abilities. |
| 604, 611 | Static abilities and continuous effects. |
| 608 | Resolving spells and abilities. |
| 613 | Layers. |
| 614-616 | Replacement and prevention effects. |
| 700-734 | Keyword actions, keyword abilities and additional rules. |
| 704 | State-based actions (704.5a: 0 or less life; 704.5b: drawing from an empty library). |
| 713 | Meld cards. |
| 723 | Preparation cards. |
| 734 | Handling illegal actions (backing out of a cast or activation, 734.1). |

How the engine backs out of a cast or activation: [casting and abilities](./docs/reference/casting-and-abilities.md). Turn flow: [architecture](./docs/reference/architecture.md).
