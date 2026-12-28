# Rules for working on SOKOL

- Write, test, commit and push. **Do not publish a release until the owner says "go".** The release is made by starting the workflow `build` by hand.
- Do not change the SOVA repository. The agreement with SOVA and DETEL is `docs/SEARCH.md` (before: `docs/PROTOCOL.md`). If it has to change, change it there and tell the owner clearly.
- This repository is public: no company name, people's names, server names, addresses, keys, passwords or real file names. Examples: `192.168.1.10`, `D:\Narocila`, `N26-0001`.
- Messages, the setup and `NAVODILA.md` are in Slovenian, with "ti". Code, comments, `README.md`, `docs/` and `CHANGES.md` are in English (American spelling).
- The owner is not a programmer. Guides have one command per code box and say what should appear after each.
- Never ask for the key or a password in the chat. They are typed on the server.
- Look up current versions (.NET, actions, runner); do not answer from memory. Pin exact versions.
- If something cannot be tested, say so. Do not write that it works.
- Only what is in `docs/PLAN.md` is built. Ideas go there under "Open questions".
- On the server SOKOL never opens, reads, copies or changes a file. Its only open port is the one for the page and the search.
- The setup asks nothing. Whatever somebody has to choose is on the page, behind the password. The page never gives a right on the server: it only shows the command for the administrator.
- SOVA gets only drawings (the rules in `docs/PLAN.md`), also when the search knows all files.
