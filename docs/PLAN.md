# Plan and decisions

## What SOKOL is

A Windows service on the server with the drawings. It keeps a live list of the drawing files and sends their **names** to SOVA, which does the searching. It has no window, no web page, no search,
and opens no port. It never opens, reads, copies or changes a file.

## Which files

| Files | Where |
|---|---|
| `.dwg` `.dxf` `.step` `.stp` | anywhere in the chosen folders |
| `.pdf` `.png` `.jpg` `.jpeg` `.tif` `.tiff` | only inside a folder named `RISBE`, at any depth |

The order folders also hold offers and contracts as PDF. Their names must not appear in the search. The name `RISBE` is a setting; case does not matter. If the chosen folder itself lies inside a
`RISBE`, everything in it counts as inside.

Always left out: names that begin with `~` or `.`, hidden and system files and folders, `$RECYCLE.BIN`, `System Volume Information`, links.

## Decisions

| Decision | Why |
|---|---|
| The name SOKOL (falcon: fast, and sees everything) | chosen by the owner before the first release, instead of the working name SRAKA |
| .NET 10.0.16, SDK 10.0.405 | the long-term version in December 2026, supported until November 2028. Version 11 is not a long-term one. |
| Windows Server 2016 or newer | .NET 10 also lists 2012 and 2012 R2, but only with Microsoft's paid extended updates, which have ended |
| No packages at all | the service, encryption and event log use Windows directly. Nothing from third parties can break or be attacked. |
| **A notice only says where to look** | after 2 quiet seconds that place is compared with the disk. So the order of notices, a lost one, or what a CAD program does while saving do not matter. |
| What is missing in a comparison is looked at once more after 2 seconds | it may be in the middle of saving |
| At most 15 seconds of waiting | a file that changes without a pause is still sent. A deletion always waits for the 2 quiet seconds. |
| Folder missing, another disk, or **suddenly empty**: nothing counts as deleted | the price: if somebody really deletes everything in the chosen folder, the old list stays until something is in it again |
| A folder that comes back is compared, and only the differences are sent | the full list would only repeat what SOVA has |
| Waiting for a folder: 5 s, then longer, at most 1 minute | looking at a local folder costs nothing, so the allowed 5 minutes are not needed |
| Files with a "reparse point" are links only if their tag says so | on a volume with **data deduplication** (or Azure File Sync) most older files have one. Leaving them out would lose those drawings. |
| The right `(CI)(RX)` on the drawings folder | it applies to folders only: the service sees names, sizes and times, and **cannot read the content of a drawing** even if it wanted to |
| A local group is offered first, but only one that may read and nothing more | adding a member changes nothing in the folder and is quick. Groups of the domain cannot have this account as a member. |
| `status` needs an administrator | only administrators may read the folder with the settings |
| `C:\ProgramData\Sokol\log` also holds `status.json` | it is the only place where the service may write |
| The installed program is not in the PATH | a server with other programs should not get its PATH changed. The setup shows the full command. |
| `uninstall` run from the installed copy | a running program cannot delete itself. It is moved to `C:\Windows\Temp`, and Windows deletes it at the next restart. Run from the downloaded file nothing remains. |
| Two commands that `help` does not show | `service` is what Windows starts, `console` is for the tests |

## The tests (section 10 of the task)

| # | Where |
|---|---|
| 1 | `test_list.py`, class `Rules` |
| 2, 3, 4, 7 | class `Changes` |
| 5, 6 | class `Many` |
| 8, 9 | class `Away` |
| 10 | class `Names` |
| 11, 12 | `test_service.py` |
| 13 | after every single test of `test_list.py`, and in `test_service.py` |
| 14 | `measure.py` |

**Not tested, because a GitHub runner cannot do it: a restart of the whole server.** The start type, the account and the start without SOVA and without the folder are tested; the restart itself is in the
checklist in `NAVODILA.md`. Also not tested: Windows Server 2016 and 2019, Server Core, a server in a domain, a real volume with deduplication (only a file with such a tag), and a real SOVA.

## Open questions

- Which version of Windows Server it is.
- **Search for the other apps.** SOKOL gives the list to SOVA only. If other apps should search too, the simplest way is that they ask SOVA; that belongs into SOVA. SOKOL could also send to several
  addresses, but then every app would need its own list and its own search.
- Should SOVA show "the folder is away" separately? Now only `sokol status` and the Event Log say it, because `hello` goes on. It would need one more field in `hello`.
- Signing the program (a certificate costs money every year) would end the questions of SmartScreen.
