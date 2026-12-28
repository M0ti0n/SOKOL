# Changes

## 0.2.0 (not released yet)

- The window has tabs: many searches can be open at the same time. Every tab has its own words, kind of files, order, list, chosen files and place in the list. Several tabs are there again after the next start.
- The tabs lie in the title bar, so they take no room from the list.
- The window is sky blue at the top instead of grey, with a gold line on the tab in front. Strong contrast in Windows keeps its own colors.
- A whole path in the search box, copied from Explorer or a mail, finds that file or folder.
- Fixed: a `sokol.exe` with the property "read-only" could be installed, but not updated or removed.
- Fixed: `check "D:\Folder\"` in PowerShell said that the folder does not exist.
- Fixed: in the smallest window a hint was cut off, and screen readers had no name for the search box.

## 0.1.0 (pre-release)

The first version. While it was made, test builds were numbered up to 0.2.2; everything from them is in it.

- `sokol.exe`: a Windows service that keeps a live list of all files and folders in the chosen folders. It starts by itself with the server.
- `sokol-iskanje.exe`: a window for the computers, like "Everything". It opens a file in its usual program, opens its folder, and copies files or their paths as in Explorer.
- Columns can be shown, hidden, moved and sorted up or down. The window remembers all of it.
- Drawings are sent to SOVA (`docs/PROTOCOL.md`). SOVA is optional.
- Other apps and AI can search too (`docs/SEARCH.md`).
