# Plan and decisions

## What SOKOL is

Two programs, one of them for two systems:

- **`sokol.exe`**, a Windows service on the server with the files, with a page for the browser: the search, and the settings of the server. It keeps a live list of all files and folders in the chosen folders, answers searches, and sends the names of the **drawings** to SOVA.
  It never opens, reads, copies or changes a file.
- **`sokol`**, the same program for a **Linux server** (64-bit Intel or AMD, systemd). Wished by the owner, first for a test at home.
- **`sokol-iskanje.exe`**, a window for the computers, like the program "Everything". It asks the service, and opens a file over the network with the rights of the person who uses it.

The page and the search are always there. Sending to SOVA is not offered any more, because SOVA asks by itself now.

## Which files go to SOVA

The search has all files (except those that are always left out). SOVA gets only these:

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
| **Decided by the owner:** SOKOL replaces "Everything" for the files on the server | search over all files, a window, open in the usual program. |
| **Decided by the owner (28. 12. 2026):** SOKOL has a page for the browser, as the other apps have | "I thought it is the same as the rest of the apps that you connect to through the browser". Before, there was only the window, and the setup asked for everything in the command line. The page also serves tablets and computers with Linux. |
| The setup asks nothing | nobody has to know a path by heart: folders are chosen by clicking. What the setup cannot know, the page asks. |
| The settings have a password, the search has none | everybody may see the names in the chosen folders, but not choose other folders. The first password needs a code from the server, so that nobody else in the network can be the first. |
| The service keeps what is chosen (`nastavitve`), the setup what it decided (`install.json`) | the service has to save, and must not be able to change its own port or rights. The setup only reads the folder of the service and never writes there, because the service could lead it to another file. |
| The page never gives a right on the server; it shows the command `sokol allow …` | the service would need the rights of an administrator for it, and everything that goes wrong in it would go wrong with those rights |
| The page is plain HTML, CSS and JavaScript inside the program | nothing to build, nothing from the internet, still one file |
| Only our own page may ask (`Origin`, and a name that belongs to this server) | a page on the internet could otherwise use the browser of somebody in the company, also with a trick with names (DNS rebinding) |
| After 5 wrong passwords a minute of waiting; one try at a time | guessing would take years, and it cannot keep the processor busy |
| Changing the folders makes the lists again, all of them | simple and always right. 400,000 files need about 8 seconds, and the search says so meanwhile |
| No sign-in for the search | as with "Everything" now, everybody in the network can see the names. The setup says so before it asks for folders. Folders that not everybody may see must not be chosen. |
| The window is a program, not a web page | a web page may not open a file from the network in AutoCAD |
| The window uses .NET Framework 4.8 | it is a part of Windows 10 and 11: one file below 1 MB, nothing to install. The letters are inside it (230 kB). |
| **Decided by the owner:** the window has tabs, each with its own search | with the keys of a browser. Only the tab in front asks the server, so many tabs cost the server nothing; a tab is refreshed when it comes to the front. The columns are the same in all tabs, the order is not. |
| **Decided by the owner:** the window looks like the other apps of the family | letters (Barlow), line pictures, round corners, white sheet on a grey-green floor, one dark blue main button; approved as a mockup. The controls are still those of Windows, only drawn by the window, so keyboard and screen readers work. Rows are 26 pixels high, because in a search the number of files in sight matters more. |
| **Decided by the owner:** the falcon is 36 pixels high | the same in all apps of the family |
| **Decided by the owner:** files with chosen endings are not shown | backup copies and temporary files at first. The choice belongs to the person and stays on the computer; the server only leaves them out and counts them. The number is always shown, so that no file seems to be missing. Drawings can be hidden only in the settings, not with one click. SOVA is not touched by it. |
| **Decided by the owner:** the tabs lie in the title bar, which is light sky blue (`#8CC3EC`) with dark words and a gold line on the tab in front | the list gets the row that the title had. The name of the server is still in the taskbar. For Windows it stays an ordinary window: moving, snapping, double click, its menu. Each app of the family has its own color at the top; white words would be hard to read on this one. |
| Several tabs come back after the next start, a single one begins empty | who has many searches open wants them back; who only searches once expects an empty box |
| At most 50 tabs | a mistake at the keyboard should not open thousands |
| The page copies the path, it does not open files | a web page may not. Opening from the page through the window is planned for 0.5.0. |
| The window opens files with the person's own rights | so the service still needs no right to read them, and nobody can open more than before |
| The window asks before it starts a program (`.exe`, `.cmd` ...) and when the server suddenly names another place for a folder | http is not encrypted; somebody in the network could pretend to be the server |
| The window copies files, but does not delete, rename or move them | a search is not the place for a mistake on the server; Ctrl+Enter opens the folder in Explorer |
| Requests with an `Origin` header of another page are refused | so a page on the internet cannot ask through somebody's browser |
| Windows itself (http.sys) holds the port | the service needs no more rights, and its process listens nowhere |
| The name SOKOL (falcon: fast, and sees everything) | chosen by the owner before the first release, instead of the working name SRAKA |
| .NET 10.0.16, SDK 10.0.405 | the long-term version in December 2026, supported until November 2028. Version 11 is not a long-term one. |
| Windows Server 2016 or newer | .NET 10 also lists 2012 and 2012 R2, but only with Microsoft's paid extended updates, which have ended |
| No packages in the service | the service, encryption and event log use Windows directly. Nothing from third parties can break or be attacked. |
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
| `C:\ProgramData\Sokol\log` also holds `status.json` | there the service may write, and in `nastavitve` |
| The installed program is not in the PATH | a server with other programs should not get its PATH changed. The setup shows the full command. |
| `uninstall` run from the installed copy | a running program cannot delete itself. It is moved to `C:\Windows\Temp`, and Windows deletes it at the next restart. Run from the downloaded file nothing remains. |
| Two commands that `help` does not show | `service` is what Windows starts, `console` is for the tests |
| **Asked for by the owner (29. 12. 2026):** https with an own certificate, like the other apps | `sokol https`. Not by itself in the setup, because every PC has to trust the server once, and on Linux Caddy has to be installed. Plain http stays, because SOVA, DETEL and the window use it. |
| Windows: a CA of this server, valid 15 years, and from it a certificate for 5 years; both in the store of the computer | http.sys holds https as it holds http, so the service never sees a key. A PC trusts the CA once, also for the next certificate. |

### Only on Linux

| Decision | Why |
|---|---|
| One source for both systems | the list, the search and the sending are the same and are tested on both; only `src/Linux.cs` is different |
| An own account `sokol` that cannot sign in and has no rights; systemd shows it the whole disk only for reading | the same as the account of the service on Windows. It may write only in `/var/log/sokol` and `/var/lib/sokol`. |
| An account `sokol` that somebody else made is never used | it could belong to a person |
| The right is an ACL for this account: only "go through" for the folders above, names for the folder itself | on Linux "read a folder" means only its names. A group that already may read is offered too. Files made later take an entry over from their folder, so the service would be allowed to read those; Linux has no way to give new folders the right without that. SOKOL never opens them, and the setup says so. |
| Everything that was given is taken back when the folder or SOKOL is removed | as on Windows |
| Every folder is watched from the moment it is read, with `inotify` directly | with `FileSystemWatcher` of .NET on Linux a folder was now and then lost after quick moving and renaming, and its changes were not seen until the night (`test_random_work` failed in 2 of 70 runs; with `inotify` in none of 69). What exactly goes wrong in .NET was not found. A notice belongs to the folder itself, so it does not matter how often it was moved. |
| https goes through Caddy, `/etc/caddy/sokol.caddy`, port 8446 | the same Caddy and CA as the other apps (8443 KOS, 8444 SOVA, 8445 DETEL). The part of the others is not changed, and when something goes wrong everything is put back. Whose request it is, Caddy says; only from this server that is believed. |
| Kestrel holds the port, not `HttpListener` | `HttpListener` on Linux opens the port before it is ready, and a request in that moment ended the program (.NET 10.0.16; `test_asked_while_it_starts`). It is also an old part that is hardly maintained. Kestrel comes with .NET too, so there is still no package. On Windows, http.sys stays. |
| The program itself answers only addresses of a local network (private ones, and those in the networks of the server) | on Windows a rule of the firewall does this. Many Linux servers have no firewall switched on. With `ufw` switched on, rules for the usual private networks are added too. |
| `firewalld` is not changed, only the commands are shown | it was not possible to test it |
| The key for SOVA is not encrypted | Linux has nothing like the encryption of Windows that every server would have. The file can be read only by root and the service. |
| `fs.inotify.max_user_watches` is raised to 524,288 when it is lower | Linux watches every folder separately. When it is still not enough, the folder is compared every 10 minutes, and `status` says so. |
| Folders from another computer (NFS, SMB) are refused | Linux gives no notice about changes that others make there |
| Names that are not valid text are left out | nobody could open such a file with the name that SOKOL would send |
| A `tar.gz`, no package for apt | one file that works the same everywhere, and it keeps the mark "this is a program" |

## The tests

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
| search, MCP, settings | `test_search.py` |
| the page | `test_page.py`, in Chrome, also as on a phone |
| Linux: setup, service, rights, firewall, update, uninstall | `test_linux.py`, on Ubuntu 24.04 and 26.04 |
| the window | `test_pc.py`: typing, opening over a share, server away, questions, tabs, hidden files |

**Not tested, because a GitHub runner cannot do it: a restart of the whole server.** The start type, the account and the start without SOVA and without the folder are tested; the restart itself is in the
checklist in `NAVODILA.md`. Also not tested: Windows Server 2016 and 2019, Server Core, a server in a domain, the window on Windows 10 and 11 (only on Windows Server with a desktop), several screens with different scaling, a real AI at `/mcp`, a real volume with deduplication (only a file with such a tag), and a real SOVA.

**Linux, not tested:** a restart of the computer, other systems than Ubuntu 24.04 and 26.04, a server with a real Samba and the window on another computer, `firewalld`, SELinux, disks with ZFS or Btrfs, 400,000 files.

## Open questions

- Several numbers at once (`1606-10-02, 1607-10-02`, or cells copied from Excel) as "one or the other". Now all words must be in the name, and the window advises one tab for each number.
- Small writing mistakes (`nosilci` for `nosilec`, y and z changed). Now nothing is found, and the window advises only the beginning of the word.
- Which version of Windows Server it is.
- **An app for Linux** with the same look (wished by the owner). The page does the searching there now; what is missing is opening a file. Which Linux, and how the shared folder is mounted there, is not known yet.
- **Files on the computer itself** as a separate choice in the window (wished by the owner, for later).
- KOS, GNEZDO, DETEL and SOVA can ask SOKOL (`docs/SEARCH.md`); their part is in their own repositories.
- Take out the sending to SOVA (`src/Sender.cs`, `docs/PROTOCOL.md`, most of `test_list.py`), which nobody uses now. The owner decides.
- **0.5.0:** a double click on the page opens the file through the window, when the window is on that computer.
- Tray icon and a key that opens the window from everywhere, as in "Everything".
- Should SOVA show "the folder is away" separately? Now only `sokol status` and the Event Log say it, because `hello` goes on. It would need one more field in `hello`.
- Signing the program (a certificate costs money every year) would end the questions of SmartScreen.
