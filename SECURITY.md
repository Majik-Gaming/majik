# Reporting a Security Issue

Please do **not** report security problems in public (discussions or pull requests).

Instead, use [private vulnerability reporting](https://github.com/Majik-Gaming/majik/security/advisories/new) on this repository, or email **bg9m9r@proton.me**, with:

- A description of the issue
- Steps to reproduce (or a minimal proof-of-concept)
- The affected commit, branch or release, if known
- Whether you intend to disclose publicly, and on what timeline

You should receive an acknowledgement within 7 days. If you do not, please send it again.

## Supported versions

Only the `main` branch of each Majik repository is supported. Older commits are not patched; pin to a recent commit and update regularly.

## Scope

In scope:

- `Majik-Gaming/majik` (engine, bot, console tooling, legacy server)
- `Majik-Gaming/majik.client` (desktop client and its releases)

There is no hosted Majik service. The web portal (`majik.portal`) is archived.

Out of scope:

- Wizards of the Coast intellectual property (this project operates under the [WotC Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy); IP concerns go to Wizards, not us)
- Third-party services (GitHub, Auth0): report directly to them
- Social-engineering or physical-access attacks against the maintainer

## Coordinated disclosure

We will work with reporters to publish a fix and advisory at the same time. Credit will be given in the advisory unless the reporter requests anonymity.
