# The agreement between SOKOL and SOVA, version 1

> **Not used any more (28. 12. 2026).** SOVA asks SOKOL with `POST /api/search` ([SEARCH.md](SEARCH.md)), as DETEL does. SOKOL can still send the list, but the page offers it only where it had been set up before.

SOKOL runs on the Windows server where the drawings are and knows which files exist. SOVA keeps the list and searches it. This document is complete: SOVA's part can be built from it
alone. `tests/sova.py` is a small working example of SOVA's side, and SOKOL is tested against it.

SOKOL always calls, SOVA only answers.

## The request

`POST <address>/api/files`

| Header | Value |
|---|---|
| `Authorization` | `Bearer <key>`. The key starts with `sova_`, has no spaces and at most 505 characters. An administrator makes it in SOVA. |
| `Content-Type` | `application/json; charset=utf-8` |
| `Content-Length` | always there; at most **500,000 bytes** (SOVA may refuse anything over 1 MB) |

- The body is one JSON object in UTF-8. Letters such as č, š and ž are sent as they are, not as `\u010d`.
- SOKOL sends **one request at a time**, also when it watches several folders, and the next one only after the answer to the one before.
- It waits at most **30 seconds** for an answer. Redirects are not followed.

## Fields that are in every request

| Field | Type | Meaning and limits |
|---|---|---|
| `v` | number | the version of this agreement, now `1` |
| `kind` | text | `start`, `part`, `done`, `changes` or `hello` |
| `root` | text | the short name of the chosen folder: `a`-`z`, `0`-`9` and `-`, 1 to 40 characters, never begins with `-`. Real paths of the server are never sent. |
| `run` | text | 32 characters `0`-`9`, `a`-`f`; random, new for every full list |
| `n` | whole number | counts the requests of one `run` from 0 without gaps. `hello` has no number of its own (see below). |

Every `root` has its own `run`, its own `n` and its own list. They have nothing to do with each other.

## A file

| Field | Type | Meaning and limits |
|---|---|---|
| `p` | text | the path from the chosen folder, with `/`. Never empty, never begins or ends with `/`, has no `\`, no empty part, no `.` or `..` as a part. At most 32,767 characters. Usually below 260. |
| `s` | whole number | the size in bytes, 0 or more (can be above 4 GB) |
| `t` | text | the time of the last change in UTC, whole seconds: `2026-12-01T08:15:30Z` |

- `p` is **exactly** the name that Windows has. SOVA compares paths character by character; `a.dwg` and `A.dwg` are different paths. When only the case of a name changes, SOKOL sends
  `del` for the old and `put` for the new one.
- Names are not normalized. A `Č` can be one character or two (`C` and a combining caron). Fold them only for searching, and keep the original for opening the file.
- `s` and `t` come from the folder, not from the file. In rare cases (hard links) they can be out of date.

## The full list

```json
{"v": 1, "kind": "start", "root": "narocila", "run": "7f3a0c5e9b1d4f2286aa31c07de45b90", "n": 0}
{"v": 1, "kind": "part", "root": "narocila", "run": "7f3a0c5e9b1d4f2286aa31c07de45b90", "n": 1, "files": [{"p": "2026/N26-0001 Stroj/RISBE/1606-10-02 Plošča.dwg", "s": 184320, "t": "2026-12-01T08:15:30Z"}]}
{"v": 1, "kind": "done", "root": "narocila", "run": "7f3a0c5e9b1d4f2286aa31c07de45b90", "n": 2, "count": 1}
```

1. `start`: SOVA begins a new, empty list next to the old one. If it was already loading another list for this `root`, it throws that one away.
2. `part`: `files` has 1 or more files. A path comes only once in a full list. For an empty list there is no `part`.
3. `done`: `count` is the number of all files. If SOVA has the same number, the new list takes the place of the old one **in one step**. If not, SOVA throws the new list away and answers `409`.

Until then people search in the old list.

SOKOL sends a full list after every start of the service, after a `409`, and when more than 100,000 changes have collected.

## Changes

They come after `done`, in the same `run`, and `n` goes on.

```json
{"v": 1, "kind": "changes", "root": "narocila", "run": "7f3a0c5e9b1d4f2286aa31c07de45b90", "n": 3, "items": [
  {"op": "put", "p": "2026/N26-0001 Stroj/RISBE/1606-10-03.dwg", "s": 90112, "t": "2026-12-01T09:00:00Z"},
  {"op": "del", "p": "2026/N26-0001 Stroj/RISBE/old.dwg"},
  {"op": "deldir", "p": "2025/N25-0412 Test"}]}
```

| `op` | Other fields | What SOVA does |
|---|---|---|
| `put` | `p`, `s`, `t` | adds the file, or replaces its size and time |
| `del` | `p` | takes this one file off the list; if it is not there, nothing |
| `deldir` | `p` | takes off every file whose path begins with `p` + `/`; if there is none, nothing |

- The items are applied **from the first to the last**, all of them in one step together with the new `n`.
- `items` can be empty (rare). A renamed folder is a `deldir` and then a `put` for each file, possibly over several requests.

## A sign of life

After a minute with nothing else to send:

```json
{"v": 1, "kind": "hello", "root": "narocila", "run": "7f3a0c5e9b1d4f2286aa31c07de45b90", "n": 3, "count": 48211, "version": "0.1.0"}
```

- `n` is the number of the **last request that was sent**, not a new one.
- `count` is how many files SOKOL has. `version` is SOKOL's version, at most 20 characters.
- SOVA answers `200` when `run`, `n` and `count` are the same as its own, otherwise `409`. So a difference repairs itself within a minute.
- SOVA keeps the time of the last request of each `root` and shows it. More than 10 minutes of silence is a reason for a warning.
- When the folder or its disk is away, SOKOL **keeps** the list and goes on saying `hello`. Only after a start of the service with the folder missing is there silence, because there is no list yet.

**The setup uses `hello` as a test:** it sends one with a new random `run`, `n` 0 and `count` 0. SOVA answers `409` as to every run it does not know, and changes nothing. With that the setup knows
that the address and the key are right. So for an unknown `run` the answer must be `409`, not `400` or `404`, also when the `root` itself is not known yet.

## Answers

| Answer | When SOVA gives it | What SOKOL does |
|---|---|---|
| `200` with `{"ok": true}` | taken, or already taken earlier (see below) | goes on |
| `409` with `{"need": "full"}` | the `run` is not known, a number is missing, or `count` is wrong | sends the full list. The first time at once, then after 5, 10, 20 ... seconds, at most 5 minutes |
| `401`, `403` | the key is wrong or was revoked | the same request again every 5 minutes |
| `400`, `413` | the request is against this agreement | sends the full list once at once. If something is refused again within an hour, it waits an hour |
| `429`, `5xx`, no answer | SOVA is away | the same request again after 5, 10, 20 ... seconds, at most 5 minutes |
| anything else, also `404`, a redirect, and a `200` without `{"ok": true}` | this is not SOVA, or a SOVA without this part | like "SOVA is away", with another message in `sokol status` |

**A `200` without `{"ok": true}` does not count.** Otherwise a sign-in page that answers everything with 200 would look like SOVA.

## The same request twice

When an answer is lost, SOKOL sends the same request again, with the same `run` and `n`. SOVA must then answer `200` and **not apply it twice**. In this order:

| Request | SOVA's state | Answer |
|---|---|---|
| `start` | always | begin (again) with an empty list; `200` |
| `part`, `done` | this `run` is loading, its last number is `x` | `n` = `x`: `200`, already done. `n` = `x`+1: take it. Otherwise `409` |
| `part`, `done` | this `run` is already the live list and `n` is not higher than its last number | `200`, already done |
| `part`, `done` | anything else | `409` |
| `changes` | this `run` is the live list, its last number is `x` | `n` ≤ `x`: `200`, already done. `n` = `x`+1: take it. Otherwise `409` |
| `changes`, `hello` | this `run` is not the live list | `409` |

SOVA should store the live list together with its `run` and last `n`. Then a restart of SOVA needs no full list.

## What SOKOL leaves out

Files that cannot be sent (names that are not valid Unicode), hidden and system files, names that begin with `~` or `.`, links, and folders it may not read. This is about SOVA only: SOKOL's own search (docs/SEARCH.md) knows all files. PDF files and pictures are only sent from
inside a folder named `RISBE` (a setting). SOVA must still check every `p` itself and only ever open files that are on the list, below the folder that an administrator connected with this `root`.

## What was made more exact than in the first draft

The draft was section 7 of the task. Nothing was taken away. These points were open and are now decided:

1. A `200` counts only with `{"ok": true}` in it.
2. A `hello` with an unknown `run` gets `409`; the setup relies on it.
3. `hello` is compared (`run`, `n`, `count`), and a difference gets `409`.
4. Paths are compared exactly, with big and small letters.
5. After `400` or `413` the full list is sent once at once, and only a second refusal within an hour means an hour of waiting.
6. While a folder is away, `hello` goes on. "SOKOL reported" therefore does not say that the disk is there.
7. The limit is 500,000 bytes, the form of `root` and `run` is fixed, and what to do with a repeated or unknown request is written down for each kind.
