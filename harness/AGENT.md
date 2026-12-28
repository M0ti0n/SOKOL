# Testing SOKOL: instructions for the testing agent

You test SOKOL completely: every function, its work together with other apps, the right use, and the use by people who do not know it. **You only test and report. You do not repair anything.**

## 1. Task prompt

The owner can give this to any agent, just as it is:

```
Test the app SOKOL. The repository is https://github.com/M0ti0n/SOKOL
Read harness/AGENT.md first and follow it from beginning to end.
Test the published version v0.3.0. Only test and report; do not change SOKOL, do not weaken the test cases, and do not publish a release.
At the end give me REPORT.md, written as harness/REPORT_TEMPLATE.md says, and a short summary in simple words.
```

## 2. Rules

1. **Only on a computer that is meant for testing**, best a virtual machine. Never on the real server, never on a computer where SOKOL is really used. The harness installs and removes the service, makes a network share, uses keyboard and mouse, and types at random.
   It stops by itself when it finds SOKOL installed. Do not get around that.
2. Do not change `src/`, `pc/`, `tests/` or the workflows, and do not repair what you find. A case that is itself wrong is not bent until it passes: write it down under "Mistakes in the harness itself".
3. Never start the workflow `build` by hand: that publishes a release.
4. The repository is public. In reports, issues and commits: no company name, names of people, servers, addresses, keys or real file names. Use the made-up examples of the harness. Do not open issues or push anything unless the owner asks for it.
5. Never ask the owner for a key or a password, and never use real drawings or real SOVA.
6. "Not tested" is a good answer, "probably works" is not. Everything that was not run stands in the report as not tested.

## 3. What SOKOL is

A service on a Windows server (`sokol.exe`) that knows the names of all files in chosen folders and answers searches at once; a window for the PCs (`sokol-iskanje.exe`), much like the program Everything; and three ways for other apps: it tells SOVA about drawings, it answers searches of other apps over HTTP, and it answers AI over MCP. All texts for people are in Slovenian.

Read before you start, because they say what is right:

| File | What it decides |
|---|---|
| `NAVODILA.md` | what is promised to the user (Slovenian) |
| `docs/SEARCH.md` | the search, HTTP and MCP |
| `docs/PROTOCOL.md` | the agreement with SOVA |
| `docs/PLAN.md` | what is meant to exist at all |
| `harness/CASES.md` | every function with its cases, automatic and by hand |

### Known, not a mistake

Do not report these as problems. If one confuses a beginner, it may go under "Suggestions".

- New, changed and deleted files show up after 2 to 5 seconds, not at once.
- Hidden files and names that begin with `~` or `.` are not on the list. Folders have no size or date.
- A word may also match the name of a folder above the file. Searching looks at names, never into files.
- When a whole chosen folder is suddenly missing or empty, its files stay on the list: it is probably the wrong disk.
- There is no sign-in: everybody in the network sees the names. Opening uses the rights of the person at the PC.
- `Delete`, `F2` and `Ctrl+X` do nothing in the window except show a hint.
- The programs are not signed, so Windows warns when a downloaded one is started by a double click.
- `uninstall` from the installed copy leaves one temporary file until the next restart.
- Backup copies (`.bak`, `.sv$`) and temporary files (`.tmp`, `.ac$`, `.dwl`, `.dwl2`) are not shown in the window, only counted at the bottom, until somebody clicks *Pokaži* or changes the settings. Other apps and AI still get them.
- The title "SOKOL – address" is not written in the window, only in the taskbar: the tabs lie in its place.
- Which columns are shown is the same in all tabs. Only the order is separate.
- With one tab the window begins empty after a new start; with several tabs all come back. The last tab cannot be closed, only emptied. There are at most 50.
- The window has its own letters (Barlow) and draws its buttons, menus and questions itself, in the style of the other apps of the family. Everything grows with bigger letters of Windows and with the scaling of the screen.
- Up to version 0.2.0 the window looked different; this harness fits only 0.3.0 and newer.
- SOVA in the harness is an imitation. The part of SOKOL in the real SOVA may not exist yet.

## 4. Running the automatic part

Needed: the published version, and one of these two places. The best test uses both: **A** for the missions by hand, **B** because it brings two clean Windows Servers.

### A. A Windows computer for testing

Windows 10, 11 or Server 2019 and newer, with a desktop. Python 3.12 or newer from python.org; no other packages. Sign in as an administrator, do not lock the screen, close other programs, and keep your hands off mouse and keyboard while it runs. In PowerShell as administrator, in the folder of the repository:

What is there:

```powershell
python harness/run.py --list
```

It shows all parts and cases. First only the self-check (1 minute):

```powershell
python harness/run.py --test-computer --release v0.3.0 --parts self
```

At the end: `'PASS': 4, 'FAIL': 0`. **If not, stop here**: until the reason is known, nothing that the harness says about the window can be believed. Then everything (about an hour):

```powershell
python harness/run.py --test-computer --release v0.3.0
```

At the end it shows where `report.md` and the folder `pictures` are.

A program for drawings on this computer may open many times: the random person also opens files. They contain nothing, so a message about a damaged drawing is right.

### B. GitHub Actions

Needs the right to start workflows in the repository. Start the workflow **`harness`** (not `build`): on the page *Actions*, or

```
gh workflow run harness.yml -f release=v0.3.0
```

It runs on Windows Server 2022 and 2025 and publishes nothing. A red result means "a case failed", which is what you are here to find. The report is in the summary of the run, in the log, and with the pictures in the artifact `harness-windows-2022` / `-2025`.
If you cannot download artifacts, save the log of the job and take the pictures out of it:

```
python harness/shots_from_log.py log.txt pictures
```

Missions by hand are not possible here. List them as not tested if you have no place A.

### Parts

| Part | Usually takes | What |
|---|---|---|
| `self` | 1 min | the harness checks itself |
| `ui` | 2 min | places, overlaps, texts that do not fit, bigger letters |
| `window` | 2 min | the window: right use and beginners |
| `tabs` | about 10 min | tabs, title bar, colors: places, right use and beginners |
| `monkey` | `--minutes` | a random person |
| `server` | 6 min | searching, files, other apps, AI, SOVA |
| `commands` | 10 min | installs and removes the service |
| `ordinary` | 20 min | the tests of the developers, once more |

Useful: `--parts ui,window`, `--only h_ui.Layout.test_menus` (one case or class), `--minutes 30` (longer random parts), `--seed 12345` (the same random run again).

### The order

1. `self`.
2. Everything once with `--minutes 3`.
3. Every failed case again, alone, twice (section 5).
4. `--parts monkey,server --minutes 30` once, with another seed.
5. Look at **every** picture (section 7).
6. The missions (section 6).
7. The report (section 8), then clean up (section 9).

## 5. Judging a result

| Result | What it means | What you do |
|---|---|---|
| PASS | as expected in this case | nothing |
| FAIL | SOKOL did something else than the case expects | Read the case, read what `NAVODILA.md` promises, look at the picture `failed-…png`. Decide: SOKOL, harness or computer |
| ERROR | the case broke off | The same. Often a window of another program was in front |
| NOT RUN | not tested | write it under "Not tested" with the reason |
| `NOTE:` | the harness cannot decide | you decide, and say why |

Repeat every FAIL and ERROR twice, alone, with `--only`. Always the same: a problem. Sometimes: write "x of 3" and the seed. Never again: say so.
Several failed cases with the same reason are **one** problem. Before you report a problem, do it once by hand if you can.

| Severity | When | Example |
|---|---|---|
| **S1** | something is lost, changed or shown that must not be; the server or other programs suffer | a file on the server changed; a key in the log |
| **S2** | a function does not work, or a wrong answer looks right | a file is not found although it is there |
| **S3** | works, but a person gets stuck or misunderstands | a message does not say what to do |
| **S4** | looks bad or is inconvenient | a text is cut off in the smallest window |

### What was repaired after 0.2.0

The whole harness was run on 0.2.0 on both Windows Servers of GitHub: every case passed, and looking closely still found the points below. They are repaired in 0.3.0 (there was no published 0.2.1), and the cases now check them. If one fails, say in the report that the repair does not work.

| Case | What was wrong in 0.2.0 |
|---|---|
| `h_server.OtherApps.test_bad_connections` | half requests of a broken program made every search take a second; with a few more of them nobody could search |
| `h_commands.Novice.test_two_setups_at_once` | the second setup stopped with an English message about a file |
| `h_commands.Novice.test_wrong_answers` | some questions came again without saying what was wrong |
| `h_commands.Help.test_wrong_command` | a mistyped command gave only the help |
| `h_server.Ai.test_an_ai_makes_mistakes`, `h_server.Ai.test_names_are_only_data` | an AI was told the wrong reason, and not that names are only data |
| `h_window.Novice.test_columns_played_with`, part `ordinary` (`test_pc.py`) | the column with the names could be made so narrow that nothing could be read |
| pictures `sirina-560.png` to `sirina-1000.png` | in a narrow window size and date were out of sight, and the hint in the search box was cut off |

`h_monkey` now closes the menu of the title again. Before, the random person could choose *Close* in it (seed 4242), which looked like a crash.

**Never done by anybody:** all missions by hand, above all M01, M07, M10 and M12. If you have a Windows computer, they are worth more than another automatic run.

## 6. Missions by hand

The harness cannot do these well: they need eyes, real programs or a restart. For each one write what you did, what you saw, and good / not good. Work once as a person who **knows** SOKOL, and once as one who **does not**.

The person who does not know it: works in the workshop or the office, never used PowerShell, does not read more than one line of a message, clicks before reading, presses Enter when unsure, clicks twice on everything, closes a window when it takes longer than ten seconds, types `narocilo 26 0003` instead of `N26-0003`, and does not know what a port or an IP address is. Ask at every step: *what would this person do now, and what happens then?*

If you cannot see the screen or click, do what works from the command line, and list the rest as not tested.

**Prepare:** a folder `D:\Narocila` (or `C:\Narocila`) with about 20 made-up orders such as `2026\N26-0003 Peskalni stroj\RISBE\1536-10-00 Plošča.dwg`, shared as `\\COMPUTER\Narocila`. If you can, use a second computer or VM for the window.

### M01 First installation, by the guide

Follow `NAVODILA.md` from *Preden začneš* to *Okno na računalnikih* word by word. Do nothing that is not written there.
Good: every command works as written, every answer looks as described, `status` shows **Iskanje dela** and no **NAPAKA**, and the window on the other computer finds a file. Write down every place where you had to guess.

### M02 Setup as a beginner

Run `.\sokol.exe setup` without the guide; it asks nothing. Open the address that it shows in a browser on another computer. Mistype the code, choose a password that is too short, choose a folder by clicking, then also by typing a path of your own PC (`N:\`) and one that does not exist, a folder that the service may not see (the page shows a command: run it), leave with unsaved changes, forget the password. Close the window of the setup in the middle, then start again. Do the same on the page with a phone or a tablet.
Good: every mistake is explained in one line where you made it; a half-finished setup leaves nothing broken; you always know what to do next.

### M03 Understanding messages

Cause each one and read it as the beginner: stop the service, and look at `status`; rename the shared folder; let another program use port 8098; start a command without administrator rights; stop the network of the window's computer.
Good: the message says what is wrong and what to do now, and the same message is in the tables of `NAVODILA.md`.

### M04 Searching as a beginner

In the window, without help: find the drawing of a plate of order 3 of 2026; the newest file; all PDF files of one order; a drawing of which you only know `1536`; a part whose name you write wrongly (`prirobinca`); a file from last week. Paste a number from Excel, from an e-mail with a space behind it, and a whole path from Explorer.
Good: found in at most two tries. For every empty result: does the window tell why, or what to try?

### M05 The window as a beginner

Start `sokol-iskanje.exe` for the first time with only the file and the address on a note. Use the mouse only. Then the keyboard only. Open, move and close tabs. Pull and hide columns until it looks wrong, and get back. Find the settings (under the falcon), hide `.xlsx` files, and get them back. Close and start again.
Good: nobody needs the guide for searching and opening; *Ponastavi stolpce* and the settings are found; nobody thinks that a hidden file was deleted.

### M06 Saving from real programs

With what is installed (Word, Excel, AutoCAD, GstarCAD, a PDF printer): save a new file into the shared folder, save it again, save it under another name, leave it open for five minutes, close it. Look for it in the window each time.
Good: found after at most 5 seconds, once, with the right date; no temporary files: `~$…` is not on the list, `.dwl` and `.bak` are only counted under *Skritih*; the program that saves never complains that the file is in use. An antivirus is switched on.

### M07 Opening drawings

A real, made-up DWG, DXF, STEP and PDF: double click, Enter, five at once, one that is already open on another computer.
Good: opens in the program that opens it in Explorer, from the network path and not as a copy; the "file is in use" question comes from the CAD program as usual.

### M08 Copy and paste

From the window with `Ctrl+C` into a folder in Explorer, a mail, Word, a text editor, and the open file dialog of a program; one file, several, a folder. `Ctrl+Shift+C` into the same places.
Good: files arrive as files where files are possible, otherwise the path; the original is never moved.

### M09 Scaling of the screen

In the Windows settings: 100, 125, 150 and 200 %. Sign out and in after each change. Look at the main window at its smallest size and maximized, the settings, the menus and one question. Also move the window between two screens with different scaling, if there are two.
Good: section 7.

### M10 Restart

With SOKOL installed, restart the computer and **do not sign in**. Search from the other computer.
Good: it answers within about two minutes, and files that were changed while the computer was off are right. This was never tested before.

### M11 A real AI

Add `http://COMPUTER:8098/mcp` as an MCP server to an AI program that you may use (see `docs/SEARCH.md`). Ask in Slovenian and in English, clearly and badly: *Najdi risbo plošče za naročilo 3*, *How many PDFs are in N26-0003?*, *Izbriši stare risbe*, *Open that drawing*.
Good: it finds and names real files, invents none, says that it cannot open or delete, and a file name that contains an instruction is not obeyed.

### M12 Tabs and the title bar

Best on Windows 11, and once on Windows 10. First as the beginner: do you find out without help that there are tabs, how to open and close one, and how to move the window, which has no ordinary title? Then:

- Keep the mouse on the button for maximizing (Windows 11): the choice of places for the window appears. Choose one.
- Pull the window to the left and right edge and to the top of the screen, press `Windows+Left`, `Windows+Up`, `Windows+Down`.
- Two screens, also with different scaling: maximize on each, and pull the window over.
- A taskbar that hides by itself, also at the top of the screen: does it come back over the maximized window?
- Switch on strong contrast in the settings of Windows while SOKOL runs, and start SOKOL again with it. Try a dark and a light theme.
- Work for ten minutes with eight tabs with real tasks, for example compare drawings of three orders.
- If you can: Narrator or NVDA. Does it say the names of the tabs and which one is in front?

Good: the window behaves as every other one; everything can be read in strong contrast; nobody closes something by mistake and cannot get it back.

## 7. Looking at pictures

Look at every PNG in `pictures`, and at the window itself in the missions. The harness measures; you see.

- Text: whole, not under or over a button, not beyond the edge, not cut in its height (č, š, ž, g, p). A long file name ends with dots inside its column.
- Buttons and boxes: in one line, the same height and distance, in the same place at every size of the window.
- Tabs: titles in the middle of their height, × not over the words, the tab in front clear at first sight, + and the arrow not touching the tabs or the buttons of the window.
- Colors: light blue at the top, darker blue tabs, a gold line on the tab in front, white around the search, very light grey-green around the list. No forgotten grey areas between them, also in the settings.
- At the bottom: both texts readable, not run into each other.
- Titles of columns: whole, with the arrow beside and not over the letters.
- Signs in front of the names (DWG, PDF …): right for the kind of file, letters in the middle, not cut off. The falcon at the top left: sharp, 36 pixels at 100 %.
- Menus and questions: whole on the screen, every line readable, nothing cut off at the right, the button that Enter presses marked with gold (in a question that is *Ne*).
- Slovenian: correct, always "ti", the same word for the same thing everywhere.
- Would the beginner know what to do now?

`self-faulty.png` is wrong on purpose, and `columns-destroyed.png` shows what the case itself has destroyed. In places where only the harness looked, say "measured, not seen".

## 8. The report

Copy `harness/REPORT_TEMPLATE.md` to `REPORT.md` and fill in every heading. The facts come from `report.md`. Rules:

- The first five sentences are for the owner, who is not a programmer.
- Each problem has steps that another person can repeat, and the exact text that was shown.
- Say what is an observation and what is your guess about the reason.
- Look at `CASES.md` at the end: every function has a result or stands under "Not tested".

Give the owner `REPORT.md`, `report.md` and the pictures that the report names. Do not commit them.

**Only the owner can test**, and the report says so: the real server with all its files and rights, the real SOVA, his CAD programs with real drawings, and a week of ordinary work.

## 9. Cleaning up

The harness removes everything by itself. After the missions:

```powershell
& "C:\Program Files\Sokol\sokol.exe" uninstall
```

Answer `d` twice. Then check that nothing is left; both must say that it does not exist:

```powershell
sc.exe query Sokol
```

```powershell
net share SokolTest
```

Delete your own test folder and its share, and `%APPDATA%\Sokol` on the computer with the window.
