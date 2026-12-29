# SOKOL

A small service for a Windows or Linux server that knows which drawing files exist on a server and tells [SOVA](docs/PROTOCOL.md) their names at once, so that people can search them there as quickly as with the program
"Everything". SOKOL ("falcon") also has its own search over all files: a page for the browser, and a small window for the computers that also opens the files. On the server it never opens a file.

![SOKOL in the browser: a search with drawings and documents found](SOKOL.png)

- **Guide for the person who installs it (Slovenian):** [NAVODILA.md](NAVODILA.md), for a Linux server [NAVODILA-LINUX.md](NAVODILA-LINUX.md)
- **The agreement with SOVA:** [docs/PROTOCOL.md](docs/PROTOCOL.md)
- **Searching from other apps and AI:** [docs/SEARCH.md](docs/SEARCH.md)
- **Decisions and open questions:** [docs/PLAN.md](docs/PLAN.md)

## How it works

| File | |
|---|---|
| `src/Rules.cs` | which names belong on the list |
| `src/Disk.cs` | everything that touches the disk: listing a folder, asking for one name, recognizing the disk |
| `src/Folder.cs` | the live list of one chosen folder. A notice from the system only says where to look; after 2 quiet seconds that place is compared with the disk |
| `src/Sender.cs` | sends the full list and the changes, repeats, waits |
| `src/Search.cs` | what somebody typed, comparing it with names, the order of results |
| `src/Web.cs`, `src/Mcp.cs` | answers on the port for the search, and for AI |
| `src/Page.cs`, `src/page/` | the page for the browser: `sokol.js` the search, `nastavitve.js` the settings of the server. No library, nothing is built |
| `src/Admin.cs` | what the settings on the page may do, the password |
| `src/App.cs` | threads, changing the folders while it runs, status file, log |
| `src/Settings.cs` | what is chosen on the page, what the setup decided, the encrypted key |
| `src/Service.cs` | the Windows service, seen from inside and from outside; Event Log |
| `src/Linux.cs` | what is different on Linux: systemd, the account, rights, the firewall |
| `src/https.sh`, `src/Certificates.cs` | https: Caddy on Linux, the certificate store on Windows |
| `src/Inotify.cs` | the notices about changes on Linux |
| `src/LinuxWeb.cs` | the port for the search on Linux (Kestrel) |
| `src/Setup.cs` | the commands `setup`, `status`, `check`, `allow`, `https`, `password`, `uninstall` |
| `pc/` | the window for the computers: C# with Windows Forms on .NET Framework 4.8. `Ui.cs` letters, pictures and controls, `Popup.cs` menus and small windows, `List.cs` the list, `Tabs.cs` and `Frame.cs` the title bar |
| `pc/fonts/` | Barlow, under the SIL Open Font License (`OFL.txt`), made smaller |

The service uses .NET 10 and no packages. The result is one `sokol.exe` for 64-bit Windows Server 2016 or newer, with .NET inside, or one `sokol` for 64-bit Linux with systemd.

## Building

The SDK version is in `global.json`, the version of .NET inside the exe in `src/Sokol.csproj`.

```
dotnet publish src -c Release -r win-x64 -o out
```

```
dotnet publish src -c Release -r linux-x64 -o out-linux
```

```
dotnet build pc -c Release -o pcout
```

Every push builds and tests in GitHub Actions on Windows Server 2022 and 2025 and on Ubuntu 24.04 and 26.04. The programs are attached to the run (artifacts `sokol` and `sokol-linux`). Starting the workflow by hand also publishes a release (a pre-release, unless that is switched off there);
see `CLAUDE.md` before doing that.

## Testing

The tests need only Python 3.12 or newer.

| Command | |
|---|---|
| `python tests/test_list.py` | the list, the notices and the sending, against an imitation of SOVA (`tests/sova.py`) |
| `python tests/test_search.py` | the search, MCP, and who may change the settings |
| `python tests/test_page.py` | the page in a real browser; needs `pip install playwright` and Chrome (`SOKOL_CHROME=chrome`) |
| `python tests/test_pc.py` | the window; needs a desktop and an administrator, makes a share and changes the window's settings |
| `python tests/test_service.py` | setup, service, update, uninstall. Needs an administrator. **Never run it on a server where SOKOL is really used.** |
| `sudo python3 tests/test_linux.py` | the same on Linux with systemd. **Never run it on a server where SOKOL is really used.** |
| `python tests/measure.py` | 200,000 drawings: time, memory, processor |

`SOKOL_EXE` is the program to test. The random work prints its `SOKOL_SEED`; set it to repeat the same work, and `SOKOL_MINUTES` for its length. `SOKOL_QUICK=10` makes the program's waiting times ten
times shorter. `sokol console <folder>` runs without a service, with `settings.json` (as version 0.3.0 had it) and logs in that folder and the key in `SOKOL_KEY`.

## Test harness

`harness/` tests a published version from outside: every function, the layout of the window, other apps, right use and use by beginners. It is written for a testing agent, which starts with [harness/AGENT.md](harness/AGENT.md). **Only for a computer that is meant for testing.**

## Measured

On a GitHub runner with Windows Server 2025 and 4 processor cores, 400,000 files, half of them drawings:

| | |
|---|---|
| first list made | 8 s |
| SOVA has the whole list | 11 s after the start |
| memory in use afterwards (working set) | 82 MB |
| most memory at any time (peak working set) | 184 MB |
| processor when nothing happens | 0.21 % of one core |
| a new drawing is in SOVA after | 2.8 s |
| a search: usual / slowest | 48 ms / 349 ms |

These are the highest numbers of the last runs. The slowest search is one that finds everything and sorts it by folder.
A server with ordinary hard disks can need longer for the first list. `sokol check` tells how long, before anything is installed.

## License

Copyright (C) 2026 the SOKOL authors.

SOKOL is free software under the [GNU Affero General Public License v3.0](LICENSE) (AGPL-3.0): you may use, change and pass it on; whoever passes on a changed version, or offers one to others over a network (a SOKOL server), has to make its source code available under the same license. The third-party software it uses keeps its own licenses: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
