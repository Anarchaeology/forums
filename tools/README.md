# Tools

How the forum archive is built. Every thread lives in one file, `threads.jsonl.gz` (one JSON line per thread,
posts included), which is read back out of the published site; the site in the repository root is built from it.
Run everything from this folder. Build needs the .NET 10 SDK (`.cs` files are single-file apps:
`dotnet run Tool.cs -- ...`); Recover needs Python 3.

## 1. Recover

```
python -I RecoverForum.py .. "PATH\TO\threads.jsonl.gz"
```

Reads the thread pages and writes the threads in the form Build takes. A rebuild from the result matches the
published site, except that threads whose last posts fell in the same minute can swap places in their board's
list (the pages show no seconds). To add threads, append lines in the same form.

## 2. Build

```
dotnet run BuildForum.cs -- "PATH\TO\threads.jsonl.gz" .. .. --repo "https://github.com/Anarchaeology/forums"
```

The second argument is the folder holding the theme images (`images\`), which is the repository itself. Writes
`index.html`, `forum\`, `thread\`, `member\`, `about.html`, `search.html`, `search.js`, `mark.js`, `random.html`, `404.html`, `style.css`,
`robots.txt`, `images\` and `data\threads.csv` (every thread, one row each) into the repository root, and removes
thread, board and member pages an earlier build made that this one doesn't. The board list is this folder's
`data\boards.tsv`. `llms.txt` isn't written by the build; it's kept by hand in the repository root.

A full rebuild doesn't match the published site exactly: threads whose last posts fall in the same minute can swap
places on the board lists. When a change touches only some files, build into another folder (the third argument)
and copy across just those files. When it changes one line on every page, change the pages as text and the builder
to match, then check that the diff holds nothing else.

## 3. Search index

The search page uses [Pagefind](https://pagefind.app), which indexes the thread pages after the build:
`npx pagefind@1.3.0 --site .. --glob "thread/*.html"` writes `pagefind\` (only the thread pages, so no other copy of the
site inside the folder gets indexed). Until it has run, the search page says search isn't available.

## Preview

`node PATH\TO\anarchaeology-photos\tools\scripts\serve-mount.js .. 8776` (the gallery repository's script) and open
http://localhost:8776. To see it with the rest of the site, mount it under `/forums/` as `AGENTS.md` describes.

## How the threads were first gathered

The threads came from about 32,000 pages the Wayback Machine saved: Funcom's forum archive (saved in 2025), the
live forum (2001-2004) and the 2001 launch forum. They were fetched with the gallery's `HarvestForum.cs`, one request
at a time, and turned into `threads.jsonl.gz` by `ExtractForum.cs`. Those saved pages were lost in November 2026, so
Extract can't be run again; it stays here as the record of how the threads were read: which boards they were placed
on (`data\board_map.tsv`, `data\launch_general_sort.tsv`), which off-topic threads were kept
(`data\offtopic_review.tsv`), and how links were rewritten.

In December 2026 damaged letters were put right in the published pages, so Recover reads them back correct and a
`threads.jsonl.gz` older than that has them wrong. 77 threads saved from the live forum had been read as UTF-8, which
turned their Windows-1252 letters and punctuation into replacement characters (or, between two letters, into
apostrophes); each was restored from the saved copy's own bytes. Build now shows a replacement character as it is.

The 2000 pre-beta board (Before the Beta, added November 2026) came from 267 saved pages of
www.anarchy-online.com/community/bulletinboard/, kept in `ao_forum_harvest\prebeta\`. `python -I make_prebeta_plan.py OUTFOLDER`
listed them and wrote the download plan, fetched with `HarvestWayback.cs` (in the Timeline's repository,
Anarchaeology/timeline).
`python -I ExtractPrebeta.py PREBETAFOLDER IN.jsonl.gz OUT.jsonl.gz` reads them and writes the threads file with the
pre-beta threads added at the end (replacing any it already had). Recover reads them back like the rest.
