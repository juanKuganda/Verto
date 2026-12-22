# Security policy

Verto is a personal fork of [Filee](https://github.com/KnifeLemon/Filee) by Myeonggu Kim (KnifeLemon),
maintained by Juan Pablo Putra Kuganda for his own use. It converts documents, PDFs, images, spreadsheets,
and Markdown offline on Windows. Verto does not check for updates and has no download mirror or update
channel; new builds are made from this repository.

## Reporting a vulnerability

Please don't open a public issue for a security problem in Verto.

Report it privately with **[Report a vulnerability](https://github.com/juanKuganda/Verto/security/advisories/new)**
on this repository's Security tab. Include the Verto version, your Windows version, what an attacker can do,
and the steps or file that show it. If a crafted file triggers it, attach the file or say how to make one.

If the problem is in upstream Filee itself rather than in this fork's changes, please also report it to
[KnifeLemon/Filee](https://github.com/KnifeLemon/Filee/security/advisories/new), so the original project can
fix it for everyone.

## Scope

In scope:

- Verto itself: the app, the command line (`%LocalAppData%\Programs\Verto\cli\verto.cmd`, a shim to
  `verto-cli.exe`; the installer does not change PATH, so `verto` alone only works if you added that
  folder to your own PATH), the per-user installer, the Explorer menu, watch folders.
- Files that make Verto do more than convert them, such as writing outside the output folder, running code,
  or reading files they shouldn't.
- How Verto downloads and checks what it fetches: at build time the rhwp engine (pinned by URL and
  SHA-256 in [`engines.json`](src/Filee.Engines/Infrastructure/engines.json)), the Noto fonts
  (`build/fetch-fonts.ps1`), and the pinned Zig toolchain for the Windows 11 menu; at runtime only
  what the user commands, namely the optional RMBG-1.4 background-removal model (downloaded once,
  only with explicit consent, then used offline) and an engine explicitly requested with
  `verto engines install` or `verto engines download`.

Out of scope:

- Bugs in the engines and libraries Verto bundles. Report those to their projects; tell us too if Verto
  should update the pinned version.
- SmartScreen warnings: Verto builds are not code-signed.
- Attacks that need someone who can already run programs as you on your computer.

Verto converts files on your own computer and never uploads them.
