# A guide for AI agents (and people) exploring this repository

This repository holds Anarchaeology's forum archive: Funcom's official Anarchy Online forums from before the beta in
2000 to the end of 2003, about 24,400 threads and 287,000 posts, rebuilt from copies the Wayback Machine saved and
shown the way the forum looked in 2002. It is published at https://anarchaeology.github.io/forums/. To find threads,
start from `data/threads.csv` rather than the pages.

## Start here

`data/threads.csv` lists every thread, one row each, oldest first. It is published with the site, so it can be read
without a clone in one request: https://anarchaeology.github.io/forums/data/threads.csv (about 8 MB, most of it the saved copies' addresses). It is UTF-8,
with quoted fields that hold commas and quotes; read it with a CSV parser (Python's `csv`, pandas), not by splitting
lines on commas. Titles and names are as their writers typed them, and some begin with `=`, `+`, `-` or `@`
("-Zagadka-"): a spreadsheet that opens the file directly reads those as formulas, so import the columns as text.
The build writes it (`tools/BuildForum.cs`).

The site's search page and its random-thread button need scripts (the search runs [Pagefind](https://pagefind.app)
in the browser), so an agent that fetches pages can't use them. Filter the list instead, then fetch only the threads
you need.

| Column | Meaning |
|---|---|
| `thread` | the thread's number, as in its address. Threads from Funcom's archive and the live forum keep the forum's own number; `l…` is the 2001 launch forum's own numbering; `p…` is a message number on the 2000 pre-beta board |
| `url` | its first page |
| `category`, `board` | where it is on the board list of August 2002 (see "How the boards are arranged" on the About page). Profession boards carry the name they got in February 2003 in brackets: `Martial Artist (Dojo)` |
| `title` | its title. `(no title)` where the saved copy has none |
| `starter` | who started it; empty when the first message wasn't saved |
| `first_post`, `last_post` | `YYYY-MM-DD HH:MM`, GMT. Where the first message wasn't saved, `first_post` is the first saved post's |
| `last_poster` | who wrote the last saved post |
| `posts` | how many posts are here, the first message included. Where parts weren't saved, the thread had more |
| `missing` | `yes` if part of the thread wasn't saved: a page (up to 20 posts), its last pages, its first message, or on the pre-beta board a message whose text wasn't kept |
| `later_replies` | how many replies written after 2003 are left out (Funcom's archive kept them; this archive stops at 2003) |
| `source` | where it was rebuilt from: `archive` (Funcom's forum archive, saved in 2025), `live` (the forum itself, saved while it was in use, mostly 2001-2004), `launch` (the 2001 launch forum), `prebeta` (the 2000 pre-beta board) |
| `saved_copy` | the Wayback Machine copy it was rebuilt from (empty for one thread) |

## The pages

Every page is plain HTML and reads without scripts.

| Address under `/forums/` | What it is |
|---|---|
| `index.html` | the board list: every board by category, with its threads and posts |
| `forum/<board>.html`, `forum/<board>-2.html`, … | a board's threads, 50 a page, the latest last post first. The board's address is its 2002 name in lower case, words joined by `-` (`next-patch`, `martial-artist`) |
| `thread/<thread>.html`, `thread/<thread>-2.html`, … | a thread, 20 posts a page. Each post has an anchor, `#post<number>`, where the saved copy gave its number. Under the posts, "The saved copy" links the Wayback Machine copy |
| `member/<number>.html` | a member's profile: their forum account number, or `n` and a short code for members known only by name. It lists the threads they started |
| `about.html` | where the threads come from, how the boards are arranged, what didn't survive |

Thread pages say in the text where pages or messages weren't saved, and when replies after 2003 are left out.

The site is hosted on GitHub Pages, which answers a burst of requests with "429 Rate limit exceeded" for the whole
site for several minutes. Fetch only the pages you need, one at a time. The domain's robots.txt asks crawlers that
collect AI training data to stay out; assistants fetching pages for someone are welcome.

## Things to know before drawing conclusions

- **Only what the Wayback Machine saved is here.** Most of the 2001 launch forum, some whole boards and much of 2003
  are missing; the About page gives each board's size in August 2002 where few of its threads survive. A thin board
  or month says more about what was saved than about what players wrote.
- **Threads sit on the 2002 board list,** whatever board they were posted on. Threads from the launch forum and from
  the boards of February 2003 were moved to the 2002 board that matches.
- **Times are GMT**, as the forum showed them in 2002.
- **Personal e-mail addresses are masked** as `[e-mail address removed]` (in a link's address, `removed`); Funcom's own
  are kept.
- **Links in posts were rewritten.** Pictures go to the Anarchaeology gallery when it has them, or else to the Wayback
  Machine; links to other sites go to the Wayback Machine as of the post's date; links to the item databases of the
  time go to the same item on auno.org; links between threads go to the threads here.
- **Signatures** are kept only from pages saved by 2004; the archive's later ones are left out.
- **Rights.** The posts are their writers' own; anyone can ask for theirs to be taken down. Anarchy Online is
  Funcom's. This is a non-commercial fan archive, not affiliated with Funcom.

## Where everything else is

| Path | What it is |
|---|---|
| `index.html`, `forum/`, `thread/`, `member/`, `about.html`, `search.html`, `random.html`, `404.html`, `style.css`, `search.js`, `mark.js`, `robots.txt` | the site, all written by the build |
| `images/` | the 2002 theme's images and members' avatars |
| `pagefind/` | the search index, written by Pagefind after the build |
| `data/threads.csv` | the thread list (above) |
| `llms.txt` | for AI agents: where the data is (served at `/forums/llms.txt`) |
| `tools/` | the programs that build the site and the board list (`tools/data/boards.tsv`); `tools/README.md` explains them |

## Searching the repository

Leave out `thread/`, `member/`, `forum/`, `pagefind/` and `images/`: they hold about 45,000 pages and thousands of
images (some 700 MB), and a search from the root drowns in them or times out. The code is in `tools/`. To find a
thread, search `data/threads.csv`.

## Changing the site

- Every page is written by `tools/BuildForum.cs` from one file of all the threads, `threads.jsonl.gz`, which is not in
  the repository; `tools/RecoverForum.py` reads it back out of the published pages. `tools/README.md` has the steps.
- **A full rebuild doesn't reproduce the published site exactly.** Threads whose last posts fall in the same minute
  can swap places on the board lists, since the pages show no seconds. For a change to the builder that touches only
  some files, build into another folder (the third argument) and copy across just the files that change; for a
  change to one line on every page (the footer), change the published pages as text and the builder to match, then
  check that the diff holds nothing else.
- To preview with the rest of the site (the logo and the links to the front page), serve a checkout of
  [anarchaeology.github.io](https://github.com/Anarchaeology/anarchaeology.github.io) at the root and this repository
  under `/forums/`, with the gallery's `serve-mount.js` from a checkout of
  [Anarchaeology/photos](https://github.com/Anarchaeology/photos), then open http://localhost:8776/forums/. From
  PowerShell or cmd, at this repository's root:

  ```
  node ../anarchaeology-photos/tools/scripts/serve-mount.js ../anarchaeology.github.io 8776 /forums/=.
  ```

  In Git Bash put `MSYS_NO_PATHCONV=1` in front of the command, or `/forums/=.` turns into a Windows path.
- What is on `main` is live within a minute or two (GitHub Pages). Wording shown on the site is checked by the owner
  before it goes live.
