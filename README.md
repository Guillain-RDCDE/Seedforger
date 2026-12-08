<div align="center">

<img src=".github/social-preview.png" width="100%" alt="Seedforger — fake your BitTorrent ratio on any tracker, shipped with the proof it can't win">

# Seedforger

### Fake your BitTorrent upload/download stats on any tracker — the most complete ratio spoofer we could build, shipped with the proof it can't actually win.

A modern **.NET 10** revival of RatioMaster: it tells a tracker you uploaded gigabytes while transferring nothing, impersonating a real client down to the last byte. And — in the same repository — the reproducible science showing why the client side is a game you cannot win.

[![CI](https://github.com/Guillain-RDCDE/Seedforger/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Guillain-RDCDE/Seedforger/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Release](https://img.shields.io/github/v/release/Guillain-RDCDE/Seedforger?color=2ea043&label=release)](../../releases/latest)
[![Platforms](https://img.shields.io/badge/Windows%20·%20Linux%20·%20macOS-30363d)](../../releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

<br>

[![Download](https://img.shields.io/badge/⬇_Download-2ea043?style=for-the-badge)](../../releases/latest) &nbsp;
[![Getting started](https://img.shields.io/badge/Getting_started-30363d?style=for-the-badge)](docs/getting-started.md) &nbsp;
[![Read the science](https://img.shields.io/badge/Read_the_science-No_Free_Ratio-1f6feb?style=for-the-badge)](https://guillain-rdcde.github.io/Seedforger/)

<img src="docs/screenshots/main.png" width="760" alt="The Seedforger main window: torrent, client picker, live status and log">

</div>

<!-- opening -->
> A tool that fakes file-sharing statistics, shipped together with the proof that it cannot win.
>
> A .NET 10 client that impersonates real peers byte for byte, plus two short papers and a runnable model showing the tracker-side reconciliation bound.
>
> Build the thing properly, then publish its limits. Part of the work of [Guillain d’Erceville](https://github.com/Guillain-RDCDE), forward deployed engineer.
<!-- opening -->

---

## What it is

A tracker can't watch you upload — it trusts the numbers your client reports. Seedforger reports **fabricated** ones. It announces invented upload/download to a tracker while transferring nothing, impersonating a real, current client down to the `peer_id` and `User-Agent`, and shaping speed and timing so the whole story stays believable to anti-cheat.

It's also **honest about its own limits**: shipped alongside the client is a small, reproducible research annex — two short papers and a runnable model — that proves, formally, that even a *perfect* version of this client is capped. A tracker doesn't *trust* your number, it *reconciles* it; once you write that reconciliation down as maths, no amount of client polish beats it.

So you get both: a genuinely serious ratio spoofer, **and** the proof of why the honest move is to actually seed. Use the first; believe the second.

> [!WARNING]
> **Educational and security-research artifact.** Faking your ratio breaks the rules of virtually every private tracker and can get you banned. Nothing here makes fake stats *undetectable* — the whole conclusion is the opposite. Use only where you are permitted to. **You are responsible for what you do with it.**

## Run it in 30 seconds

No installer — a single file. Grab the build for your platform from the [**latest release**](../../releases/latest):

| Platform | Download | Requires |
|---|---|---|
| **Windows** (recommended) | `Seedforger-lite-win-x64.exe` &nbsp;·&nbsp; ~0.5 MB | the free [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0/runtime) |
| **Windows** (portable) | `Seedforger-win-x64.exe` &nbsp;·&nbsp; ~17 MB | nothing — fully self-contained |
| **Linux / macOS** | `Seedforger-gui-*` (GUI, ~23–26 MB) · `Seedforger-cli-*` (headless, ~13–15 MB) | nothing — self-contained |

Every file is listed with its SHA-256 in the release's `SHA256SUMS.txt`. Package managers and the Linux Flatpak: [docs/packaging.md](docs/packaging.md).

The **graphical app** and a **headless command line** drive the same engine:

```bash
# Dry-run one announce and print exactly what the tracker says back
./Seedforger.Cli --test-announce -t movie.torrent --client qBittorrent
```

New to this? The [**guided setup**](docs/getting-started.md) probes each torrent and walks you to one that will genuinely earn ratio, with safe defaults.

## More

**[Reference](docs/REFERENCE.md)** — what it does in detail, the *No Free Ratio* science annex, the documentation index, and how to build it.

## Lineage

**RatioMaster** → [NikolayIT/RatioMaster.NET](https://github.com/NikolayIT/RatioMaster.NET) (MIT) → [sergiye/RatioMaster](https://github.com/sergiye/RatioMaster) → **Seedforger**: a modern .NET rewrite that took the old idea as far as it could go — a modern client database, HTTPS, swarm-aware announces, a real peer-wire engine, campaigns, guided setup, i18n, portable settings — and then answered the question the old tools never asked, with a formal science annex.

## License

[GNU GPL v3.0](LICENSE) (GPL-3.0-only). Provided as-is, without warranty. Seedforger derives from [sergiye/RatioMaster](https://github.com/sergiye/RatioMaster), whose code was published under GPL-3.0, and from [RatioMaster.NET](https://github.com/NikolayIT/RatioMaster.NET) (MIT, GPL-compatible). Lineage, dates and upstream copyrights: [NOTICE](NOTICE).

---

<p align="center">If this project is useful to you, you can buy me a coffee :)<br><br><a href="https://ko-fi.com/guillainrdcde"><img src="https://ko-fi.com/img/githubbutton_sm.svg" alt="Support me on Ko-fi"></a></p>
