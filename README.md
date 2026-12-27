# SOKOL

A small Windows service that knows which drawing files exist on a server and tells [SOVA](docs/PROTOCOL.md) their names at once, so that people can search them there as quickly as with the program
"Everything". SOKOL ("falcon") itself has no window, no web page and no search. It never opens a drawing and never opens a port.

- **Guide for the person who installs it (Slovenian):** [NAVODILA.md](NAVODILA.md)
- **The agreement with SOVA:** [docs/PROTOCOL.md](docs/PROTOCOL.md)
- **Decisions and open questions:** [docs/PLAN.md](docs/PLAN.md)

## How it works

| File | |
|---|---|
| `src/Rules.cs` | which names belong on the list |
| `src/Disk.cs` | everything that touches the disk: listing a folder, asking for one name, recognizing the disk |
| `src/Folder.cs` | the live list of one chosen folder. A notice from Windows only says where to look; after 2 quiet seconds that place is compared with the disk |
| `src/Sender.cs` | sends the full list and the changes, repeats, waits |
| `src/App.cs` | threads, status file, log |
| `src/Settings.cs` | settings, and the encrypted key |
| `src/Service.cs` | the Windows service, seen from inside and from outside; Event Log |
| `src/Setup.cs` | the commands `setup`, `status`, `check`, `uninstall` |

It uses .NET 10 and no packages. The result is one `sokol.exe` for 64-bit Windows Server 2016 or newer, with .NET inside.

## Building

The SDK version is in `global.json`, the version of .NET inside the exe in `src/Sokol.csproj`.

```
dotnet publish src -c Release -r win-x64 -o out
```

Every push builds and tests in GitHub Actions on Windows Server 2022 and 2025. The `sokol.exe` is attached to the run (artifact `sokol`). Starting the workflow by hand also publishes a release;
see `CLAUDE.md` before doing that.

## Testing

The tests need only Python 3.12 or newer.

| Command | |
|---|---|
| `python tests/test_list.py` | the list, the notices and the sending, against an imitation of SOVA (`tests/sova.py`) |
| `python tests/test_service.py` | setup, service, update, uninstall. Needs an administrator. **Never run it on a server where SOKOL is really used.** |
| `python tests/measure.py` | 200,000 drawings: time, memory, processor |

`SOKOL_EXE` is the program to test. The random work prints its `SOKOL_SEED`; set it to repeat the same work, and `SOKOL_MINUTES` for its length. `SOKOL_QUICK=10` makes the program's waiting times ten
times shorter. `sokol console <folder>` runs without a service, with `settings.json` and logs in that folder and the key in `SOKOL_KEY`.

## Measured

On a GitHub runner with Windows Server 2025 and 4 processor cores, 200,000 drawings and as many other files:

| | |
|---|---|
| first list made | 10.9 s |
| SOVA has the whole list | 13 s after the start |
| memory in use afterwards (working set) | 60 MB |
| private memory afterwards | 44 MB |
| most memory at any time (peak working set) | 164 MB |
| processor when nothing happens | 0.21 % of one core |
| a new drawing is in SOVA after | 2.6 s |

These are the highest numbers of several runs; the first list took between 7 and 11 seconds. A server with ordinary hard disks can need longer for the first list. `sokol check` tells how long, before anything is installed.
