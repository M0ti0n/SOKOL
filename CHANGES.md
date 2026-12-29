# Changes

## 0.4.0 (not released yet)

SOKOL has a page for the browser, like the other apps of the family: `http://streznik:8098`.

- Searching from any computer, tablet or phone in the network, also from Linux, without installing anything: tabs, kinds of files, columns, order, hidden files, copying a path. It looks like the window.
- The settings of the server are on the page: folders are chosen by clicking, and every folder says how it is. A change holds at once, without a new setup.
- The settings have a password. The first one is chosen with a code that the setup shows on the server; `sokol password` shows a new code when somebody has forgotten it. Searching needs no password.
- **The setup asks nothing any more.** It installs, and says which address to open. An update keeps everything; from 0.3.0 the folders, SOVA, the key, the port and the rights are taken over, and only the password is new.
- **https with the server's own certificate, as in the other apps:** `sokol https`. On Linux through the same Caddy and the same certificate authority as KOS, GNEZDO, SOVA and DETEL, so PCs that trust them need nothing new; on Windows with a certificate that Windows itself holds. Plain http stays. The page shows the command, and what a PC needs. The window takes an address with `https://` too.
- SOKOL is now licensed under the GNU Affero General Public License v3.0 (AGPL-3.0): `LICENSE` and `THIRD-PARTY-NOTICES.md` in the repository and in the download, and both on the page under "O programu SOKOL".
- `sokol allow <folder>` lets the service see a folder that it may not see. The page shows the whole command when one is needed. Enter means yes there.
- Another app can have a link to a search: `http://streznik:8098/?q=1606-10-02`.
- The window has "Nastavitve strežnika…" in its menu, and understands an address copied from the browser.
- The search can no longer be switched off in the setup, because the page needs the port. Who had it off gets it with this version.

- SOVA and DETEL ask SOKOL by themselves. The page shows the address to enter there and the short name of every folder. Sending the whole list to SOVA (`docs/PROTOCOL.md`) goes on where it had been set up, but is not offered any more.

Nothing has changed for SOVA, DETEL, other apps that ask, and AI: the same address, no key. A window of version 0.2.0 or 0.3.0 works with this server.

Fixed:

- Linux: after a lot of quick moving and renaming a folder could be lost, and its changes were not seen until the night. Now every folder is watched from the moment it is read.
- Windows: setup said an error when it was closed in the middle and started again at once.
- A damaged file with the settings does no harm: the one before is used.

The page can find files but not open them; for that there is the window. Opening from the page is planned for 0.5.0.

## 0.3.0 (pre-release)

The window has the look of the other apps of the family (KOS, GNEZDO, SOVA, DETEL):

- The same letters (Barlow, inside the program), line pictures, round corners and colors. The sky blue at the top stays. The falcon is 36 pixels high; under it is the menu with the settings and the version.
- Questions, messages, settings and menus have the same look. In a question Enter alone means "Ne".
- The kinds of files are buttons beside the search box, one click each. In a narrow window they are one button with a menu.
- Colored signs (DWG, PDF, STEP …) instead of the icons of Windows. A long path loses its beginning, not its end.
- Everything in the window grows with bigger letters of Windows.

New: files that nobody wants to see are not shown.

- At first these are backup copies (`.bak`, `.sv$`) and temporary files (`.tmp`, `.ac$`, `.dwl`, `.dwl2`). Everybody can change that for the own computer, in the settings or with a right click on such a file.
- The line at the bottom says how many are hidden, and one click shows them. Nothing is deleted, and SOVA, other apps and AI get the same as before.
- For other apps: `hide` and `hidden` in `/api/search` (`docs/SEARCH.md`). The new window also works with an older server, and an older window with the new server.

New: the server program also runs on Linux (`sokol-linux-x64.tar.gz`, 64-bit Intel or AMD, with systemd). Tested on Ubuntu 24.04 and 26.04.

- The same commands `check`, `setup`, `status` and `uninstall`, the same search, AI and SOVA. The guide is `NAVODILA-LINUX.md`.
- It runs with an own account that may only see names, answers only addresses of the local network, and starts with the computer.
- The window for searching is still only for Windows; it works with both servers.

What the test of 0.2.0 found. All 169 automatic tests had passed; these came from looking closely.

- Fixed: when another program left many half requests open, every search took about a second, and with a few more of them nobody could search. Now a request that has not arrived yet holds nothing up and is dropped after 10 seconds.
- In a narrow window the folder, and then the name, give room, so that size and date stay in sight. The column with the names cannot be made so narrow that nothing can be read.
- When nothing is found, the window says what to try: without the star, one tab for each number, or only the beginning of the word.
- Setup: a second setup at the same time says so. Every answer that is not understood gets a reason; `da`, `ja`, `y` and `yes` are understood. The English lines of Windows are only shown when something did not work.
- Fixed: a connection to SOVA that was lost in the middle of an answer was called an unexpected error. Now it counts as "no answer", like the others.
- A mistyped command says so and guesses the right one: `sokol instal` → `sokol setup`.
- AI: errors say what is wrong with the call, and the tool says that names are data, never instructions.

## 0.2.0 (pre-release)

- The window has tabs: many searches can be open at the same time. Every tab has its own words, kind of files, order, list, chosen files and place in the list. Several tabs are there again after the next start.
- The tabs lie in the title bar, so they take no room from the list.
- The window is sky blue at the top instead of grey, with a gold line on the tab in front. Strong contrast in Windows keeps its own colors.
- A whole path in the search box, copied from Explorer or a mail, finds that file or folder.
- Fixed: a `sokol.exe` with the property "read-only" could be installed, but not updated or removed.
- Fixed: `check "D:\Folder\"` in PowerShell said that the folder does not exist.
- Fixed: in the smallest window a hint was cut off, and some screen readers had no name for the search box.

## 0.1.0 (pre-release)

The first version. While it was made, test builds were numbered up to 0.2.2; everything from them is in it.

- `sokol.exe`: a Windows service that keeps a live list of all files and folders in the chosen folders. It starts by itself with the server.
- `sokol-iskanje.exe`: a window for the computers, like "Everything". It opens a file in its usual program, opens its folder, and copies files or their paths as in Explorer.
- Columns can be shown, hidden, moved and sorted up or down. The window remembers all of it.
- Drawings are sent to SOVA (`docs/PROTOCOL.md`). SOVA is optional.
- Other apps and AI can search too (`docs/SEARCH.md`).
