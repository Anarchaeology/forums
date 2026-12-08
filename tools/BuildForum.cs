// BuildForum.cs
// Builds the forum archive site from ExtractForum.cs's threads.jsonl.gz, in the look of the Anarchy Online
// Bulletin Board as it was in 2002 (vBulletin 2 with Funcom's "anarchytheme"). Writes, in SITEFOLDER:
//   index.html             the board list, in the 2002 categories, with each board's 2002 description
//   forum/<board>.html     thread lists, latest activity first, 50 threads a page (<board>-2.html, ...)
//   thread/<key>.html      threads, 20 posts a page (<key>-2.html, ...); launch-forum threads are l<id>
//   member/<id>.html       each member's profile, with the threads they started (<id> is their forum number)
//   about.html, search.html, search.js, mark.js, random.html, 404.html, style.css, robots.txt, images/ (the 2002 theme images, from THEMEFOLDER)
//   data/threads.csv       every thread, one row each, for agents and other tools (columns in AGENTS.md)
// With --repo, every page's footer links the repository.
// Pages left from an earlier build that this build no longer makes are removed (in forum/, thread/ and member/ only).
//
// Needs the .NET 10 SDK. Run from this tools folder:
//   dotnet run BuildForum.cs -- THREADS.jsonl.gz THEMEFOLDER SITEFOLDER [--repo URL]
// THEMEFOLDER holds images/... as saved from the 2002 forum.

#:property PublishAot=false
#:property NoWarn=IL2026;IL3050

using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

if (args.Length < 3) { Console.Error.WriteLine("Usage: dotnet run BuildForum.cs -- THREADS.jsonl.gz THEMEFOLDER SITEFOLDER [--repo URL]"); return 2; }
string threadsPath = args[0], themeDir = args[1], siteDir = args[2];
// The repository's address, without a trailing / or .git: its last part is also the site's folder (/forums/)
string repo = Regex.Replace((args.SkipWhile(a => a != "--repo").Skip(1).FirstOrDefault() ?? "").TrimEnd('/'), @"\.git$", "");
if (repo == "") Console.Error.WriteLine("warning: no --repo, so the footers have no GitHub link and data/threads.csv's addresses are relative");
string siteName = repo != "" ? repo.Split('/')[^1] : "";
RepoUrl = repo;
const int PostsPerPage = 20, ThreadsPerPage = 50;
var en = CultureInfo.InvariantCulture;

// ---- Boards, in the 2002 order ----
var boards = new List<Board>();
foreach (var f in File.ReadLines("data/boards.tsv").Where(l => l.Length > 0 && !l.StartsWith('#')).Select(l => l.Split('\t')))
    boards.Add(new Board(f[0], f[1], f.Length > 2 ? f[2] : "", f.Length > 3 && f[3] != "" ? int.Parse(f[3]) : 0, f.Length > 5 ? f[5] : ""));
var boardByName = boards.ToDictionary(b => b.Category + "\t" + b.Name);

// ---- Members are their forum accounts. Posts that don't show one (the 2001 launch forum had its own accounts, and
// some pages saved from the live forum leave the account out) go to the main forum's account with the same name; a
// name used by two accounts goes to the one with more posts. ----
// ---- Threads saved twice: a thread whose every post is also in another thread (a moved thread the Wayback Machine
// saved under both numbers) is left out, and links to it go to the other. The launch forum numbered its posts
// separately, so its threads are only compared with each other. ----
var accountByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
var movedTo = new Dictionary<string, string>();
{
    var postsByAccount = new Dictionary<(string Name, string Uid), int>();
    var postIds = new Dictionary<string, (bool Launch, HashSet<long> Ids)>();
    foreach (var line in ReadLines(threadsPath))
    {
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement;
        bool launch = r.GetProperty("src").GetString() == "launch";
        var posts = UniquePosts(r);
        postIds[r.GetProperty("key").GetString()!] = (launch,
            posts.Where(p => p.TryGetProperty("pid", out _)).Select(p => p.GetProperty("pid").GetInt64()).ToHashSet());
        if (launch) continue;
        foreach (var p in posts)
            if (Str(p, "uid") is var uid && uid != "")
            {
                var k = (Str(p, "a").ToLowerInvariant(), uid);
                postsByAccount[k] = postsByAccount.GetValueOrDefault(k) + 1;
            }
    }
    foreach (var g in postsByAccount.GroupBy(kv => kv.Key.Name))
        accountByName[g.Key] = g.MaxBy(kv => kv.Value).Key.Uid;

    var threadsWithPost = new Dictionary<(bool, long), List<string>>();
    foreach (var (key, (launch, ids)) in postIds)
        foreach (long id in ids)
        {
            if (!threadsWithPost.TryGetValue((launch, id), out var list)) threadsWithPost[(launch, id)] = list = [];
            list.Add(key);
        }
    foreach (var (key, (launch, ids)) in postIds)
    {
        if (ids.Count == 0) continue;
        string? into = threadsWithPost[(launch, ids.First())]
            .Where(other => other != key && ids.IsSubsetOf(postIds[other].Ids))
            .Where(other => postIds[other].Ids.Count > ids.Count || string.CompareOrdinal(other, key) < 0)
            .FirstOrDefault();
        if (into != null) movedTo[key] = into;
    }
    if (movedTo.Count > 0) Console.WriteLine($"threads saved twice, left out: {string.Join(", ", movedTo.Select(m => $"{m.Key} (in {m.Value})"))}");
}

// ---- Pass 1: a summary of every thread, and which page each post lands on ----
var threads = new List<ThreadInfo>();
var postPage = new Dictionary<long, (string Key, int Page)>();
var latest = new Dictionary<string, (int Rank, DateTime When, string Title, string Name)>();
var lastAvatar = new Dictionary<string, (int Rank, DateTime When, string Avatar)>();
string avatarDir = Path.Combine(themeDir, "images", "avatars");
var avatarFiles = Directory.EnumerateFiles(avatarDir, "*", SearchOption.AllDirectories)
    .Select(f => Path.GetRelativePath(avatarDir, f).Replace('\\', '/')).ToHashSet();
var joined = new Dictionary<string, (DateTime Saved, DateTime First)>();
var joinedPrebeta = new Dictionary<string, (DateTime Saved, DateTime First)>();
var memberPosts = new Dictionary<string, int>();
var started = new Dictionary<string, List<ThreadInfo>>();
foreach (var line in ReadLines(threadsPath))
{
    using var doc = JsonDocument.Parse(line);
    var r = doc.RootElement;
    if (movedTo.ContainsKey(r.GetProperty("key").GetString()!)) continue;
    var posts = UniquePosts(r);
    int n = posts.Count;
    bool noStart = r.TryGetProperty("noStart", out var ns) && ns.GetBoolean();   // the first message wasn't saved
    var t = new ThreadInfo
    {
        Key = r.GetProperty("key").GetString()!, Src = r.GetProperty("src").GetString()!, Title = Mask(Str(r, "title")),
        Board = boardByName[r.GetProperty("cat").GetString() + "\t" + r.GetProperty("board").GetString()],
        Posts = n, Pages = Math.Max(1, (n + PostsPerPage - 1) / PostsPerPage),
        PartlySaved = r.GetProperty("later").GetInt32() > 0 || r.GetProperty("gapAfter").GetInt32() > 0,
        SavedCopy = r.TryGetProperty("saved", out var sv) ? sv.GetString() ?? "" : "", Later = r.GetProperty("later").GetInt32(),
        Missing = noStart || r.GetProperty("gapAfter").GetInt32() > 0 || (r.TryGetProperty("unsaved", out var un) && un.GetInt32() > 0),
    };
    if (t.Title == "") t.Title = "(no title)";
    int i = 0;
    foreach (var p in posts)
    {
        var d = DateTime.Parse(p.GetProperty("d").GetString()!, en);
        string author = Str(p, "a");
        if (i == 0) { t.Starter = author; t.First = d; t.Icon = p.TryGetProperty("ic", out var ic) ? ic.GetInt32() : 0;
                      t.StarterUnknown = noStart || p.TryGetProperty("gap", out _); }
        if (p.TryGetProperty("gap", out _)) t.PartlySaved = t.Missing = true;
        if (d >= t.Last) { t.Last = d; t.LastAuthor = author; }
        if (!t.Key.StartsWith('l') && p.TryGetProperty("pid", out var pid)) postPage[pid.GetInt64()] = (t.Key, i / PostsPerPage + 1);
        // A member's avatar is theirs, not the post's: the last one recorded goes on all their posts and their profile.
        // Funcom's archive (saved 2025) shows each member's final avatar; otherwise the latest live-forum page decides.
        // A post showing no avatar (or one that wasn't saved) doesn't count: the archive is blank for some members
        // who had one in 2001-2003. Their profile's title and name are the last ones recorded, the same way.
        int rank = t.Src == "archive" ? 2 : 1;
        string member = MemberKey(t.Src, Str(p, "uid"), author);
        if (!latest.TryGetValue(member, out var known) || rank > known.Rank || (rank == known.Rank && d > known.When))
            latest[member] = (rank, d, Mask(Str(p, "ut")), author);
        string av = Str(p, "av");
        if (avatarFiles.Contains(av) &&
            (!lastAvatar.TryGetValue(member, out var had) || rank > had.Rank || (rank == had.Rank && d > had.When)))
            lastAvatar[member] = (rank, d, av);
        // Threads they started, for their profile; a thread whose first page wasn't saved has no known starter
        if (i == 0 && !p.TryGetProperty("gap", out _) && !noStart)
        {
            if (!started.TryGetValue(member, out var list)) started[member] = list = [];
            list.Add(t);
        }
        // A member's join month: the forum's own "Registered" month where a saved page shows one, otherwise the
        // month of their first post here. The forum showed "Jan 1970" for accounts with no join date; those count
        // as unknown. Posts on the 2000 pre-beta board count only for members with no forum posts: that board had
        // accounts of its own, and the forum's accounts began in 2001.
        string reg = Str(p, "reg");
        var saved = reg != "" ? DateTime.ParseExact(reg, "MMM yyyy", en) : DateTime.MaxValue;
        if (saved.Year < 2000) saved = DateTime.MaxValue;
        var joinedHere = t.Src == "prebeta" ? joinedPrebeta : joined;
        joinedHere[member] = joinedHere.TryGetValue(member, out var j)
            ? (saved < j.Saved ? saved : j.Saved, d < j.First ? d : j.First) : (saved, d);
        // Post counts are counted here: the saved pages' own counts are from whatever day each page was saved.
        memberPosts[member] = memberPosts.GetValueOrDefault(member) + 1;
        i++;
    }
    threads.Add(t);
    t.Board.Threads.Add(t);
    t.Board.PostCount += n;
}
foreach (var b in boards) b.Threads.Sort((x, y) => y.Last.CompareTo(x.Last));
Console.WriteLine($"{threads.Count} threads, {threads.Sum(t => t.Posts)} posts");

// ---- Output ----
Directory.CreateDirectory(siteDir);
var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
void Write(string rel, string html)
{
    string path = Path.GetFullPath(Path.Combine(siteDir, rel));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, html, new UTF8Encoding(false));
    written.Add(path);
}

// Theme images and site files
foreach (var file in Directory.EnumerateFiles(Path.Combine(themeDir, "images"), "*", SearchOption.AllDirectories))
{
    string dest = Path.Combine(siteDir, Path.GetRelativePath(themeDir, file));
    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
    if (!File.Exists(dest) || new FileInfo(dest).Length != new FileInfo(file).Length) File.Copy(file, dest, true);
}
File.WriteAllText(Path.Combine(siteDir, "style.css"), Css, new UTF8Encoding(false));
// the search page's script, and the one that marks on a thread page what a search found (from this tools folder)
foreach (string js in new[] { "search.js", "mark.js" })
    File.Copy(js, Path.Combine(siteDir, js), true);
File.WriteAllText(Path.Combine(siteDir, "robots.txt"), Robots, new UTF8Encoding(false));
File.WriteAllText(Path.Combine(siteDir, ".nojekyll"), "");

// The board list
{
    var sb = new StringBuilder();
    sb.Append(Header("", "Anarchy Online Bulletin Board", "", "", Card("Anarchaeology", "Forums", ArchiveSummary) + AgentsLink()));
    int totalThreads = threads.Count, totalPosts = threads.Sum(t => t.Posts);
    sb.Append($"""
        <table class="welcome"><tr><td colspan="2">
        <b>Welcome to the Anarchy Online Bulletin Board archive.</b><br><br>
        This is Funcom's official Anarchy Online forum as it was from before the beta in 2000, through the beta in May 2001 and on to the end of 2003,
        rebuilt from the copies the Internet Archive's Wayback Machine saved. Nothing can be posted any more.
        Read <a href="about.html">about this archive</a> for where the threads come from and what didn't survive.<hr>
        </td></tr><tr><td class="small">Total Threads: <b>{totalThreads:N0}</b> | Total Posts: <b>{totalPosts:N0}</b></td>
        <td class="small right">All times are GMT.</td></tr></table>
        <br>
        <table class="tborder"><tr class="thead"><td>&nbsp;</td><td class="left wide">Forum</td><td class="num">Posts</td><td class="num">Threads</td><td>Last Post</td></tr>

        """);
    foreach (var cat in boards.GroupBy(b => b.Category))
    {
        sb.Append($"<tr class=\"cat\"><td colspan=\"5\"><b>{Enc(cat.Key)}</b></td></tr>\n");
        foreach (var b in cat)
        {
            var last = b.Threads.FirstOrDefault();
            sb.Append($"<tr><td class=\"alt2 icon\"><img src=\"images/{(b.Threads.Count > 0 ? "off" : "lock")}.gif\" alt=\"\"></td>")
              .Append($"<td class=\"alt1 left\">{(b.Threads.Count > 0 ? $"<a href=\"forum/{b.Slug}.html\"><b>{Enc(b.Shown)}</b></a>" : $"<b>{Enc(b.Shown)}</b>")}")
              .Append(b.Description != "" ? $"<br><span class=\"small\">{Enc(b.Description)}</span>" : "")
              .Append($"</td><td class=\"alt2 num\">{b.PostCount:N0}</td><td class=\"alt1 num\">{b.Threads.Count:N0}</td><td class=\"alt2 lastpost\">")
              .Append(last is null ? "<span class=\"small\">-</span>" : LastPostCell(last, "thread/"))
              .Append("</td></tr>\n");
        }
    }
    sb.Append("</table>\n");
    sb.Append(Footer(""));
    Write("index.html", sb.ToString());
}

// Thread lists
foreach (var b in boards.Where(b => b.Threads.Count > 0))
{
    int pages = (b.Threads.Count + ThreadsPerPage - 1) / ThreadsPerPage;
    for (int page = 1; page <= pages; page++)
    {
        var sb = new StringBuilder();
        string nav = $"<a href=\"../index.html\">Anarchy Online Bulletin Board</a> &gt; {Enc(b.Category)} &gt; {Enc(b.Shown)}";
        sb.Append(Header("../", $"Anarchy Online Bulletin Board - {b.Shown}", nav, "", Card("Anarchaeology / Forums", b.Shown, b.Description != "" ? b.Description : ArchiveSummary)));
        if (b.Description != "") sb.Append($"<p class=\"small boarddesc\">{Enc(b.Description)}</p>\n");
        string pageNav = PageNav(pages, page, p => $"{b.Slug}{(p > 1 ? "-" + p : "")}.html");
        sb.Append($"<div class=\"pagenav\">{pageNav}</div>\n");
        sb.Append("<table class=\"tborder threads\"><tr class=\"thead\"><td colspan=\"3\">Thread</td><td class=\"starter\">Thread Starter</td><td class=\"num\">Replies</td><td>Last Post</td></tr>\n");
        foreach (var t in b.Threads.Skip((page - 1) * ThreadsPerPage).Take(ThreadsPerPage))
        {
            sb.Append($"<tr><td class=\"alt1 icon\"><img src=\"../images/{(t.Posts > 15 ? "hotfolder" : "folder")}.gif\" alt=\"\"></td>")
              .Append($"<td class=\"alt2 icon\">{(t.Icon > 0 ? $"<img src=\"../images/icons/icon{t.Icon}.gif\" alt=\"\">" : "&nbsp;")}</td>")
              .Append($"<td class=\"alt1 left title\"><a href=\"../thread/{t.Key}.html\">{Enc(t.Title)}</a>");
            if (t.Pages > 1)
            {
                sb.Append(" <span class=\"small\">( <img src=\"../images/multipage.gif\" alt=\"\"> ");
                IEnumerable<int> nums = t.Pages <= 5 ? Enumerable.Range(1, t.Pages) : new[] { 1, 2, 3, t.Pages };
                int prev = 0;
                foreach (int n in nums) { if (n > prev + 1) sb.Append("... "); sb.Append($"<a href=\"../thread/{ThreadFile(t.Key, n)}\">{n}</a> "); prev = n; }
                sb.Append(")</span>");
            }
            sb.Append($"<br class=\"mobile\"><span class=\"mobile small\">{Enc(t.Starter)}, {t.Posts - 1:N0} {(t.Posts == 2 ? "reply" : "replies")}</span></td>")
              .Append($"<td class=\"alt2 starter\">{Enc(t.Starter)}</td><td class=\"alt1 num\">{t.Posts - 1:N0}</td>")
              .Append($"<td class=\"alt2 lastpost\">{LastPostCell(t, "../thread/")}</td></tr>\n");
        }
        sb.Append("</table>\n");
        sb.Append($"<div class=\"pagenav\">{pageNav}</div>\n");
        sb.Append(Footer("../"));
        Write($"forum/{b.Slug}{(page > 1 ? "-" + page : "")}.html", sb.ToString());
    }
}

// Threads (pass 2)
var threadByKey = threads.ToDictionary(t => t.Key);
var linkRx = new Regex(@"(href|src)=""@(t:([^""]+)|p:(\d+)|img/)", RegexOptions.Compiled);
var goneRx = new Regex(@"<a href=""@gone[^""]*"">([\s\S]*?)</a>", RegexOptions.Compiled);
int threadPages = 0;
foreach (var line in ReadLines(threadsPath))
{
    using var doc = JsonDocument.Parse(line);
    var r = doc.RootElement;
    if (!threadByKey.TryGetValue(r.GetProperty("key").GetString()!, out var t)) continue;   // saved twice
    var posts = UniquePosts(r);
    int later = r.GetProperty("later").GetInt32(), gapAfter = r.GetProperty("gapAfter").GetInt32();
    string saved = t.SavedCopy;   // as it is: an address, so no Typed() remapping
    // The pre-beta board: messages its pages name whose text wasn't saved, and a first message that wasn't
    int unsaved = r.TryGetProperty("unsaved", out var us) ? us.GetInt32() : 0;
    bool firstLost = r.TryGetProperty("noStart", out var fl) && fl.GetBoolean();
    int index = t.Board.Threads.IndexOf(t);
    var newer = index > 0 ? t.Board.Threads[index - 1] : null;
    var older = index + 1 < t.Board.Threads.Count ? t.Board.Threads[index + 1] : null;
    for (int page = 1; page <= t.Pages; page++)
    {
        var sb = new StringBuilder();
        int boardPage = index / ThreadsPerPage + 1;
        string nav = $"<a href=\"../index.html\">Anarchy Online Bulletin Board</a> &gt; {Enc(t.Board.Category)} &gt; " +
                     $"<a href=\"../forum/{t.Board.Slug}{(boardPage > 1 ? "-" + boardPage : "")}.html\">{Enc(t.Board.Shown)}</a> &gt; {Enc(t.Title)}";
        sb.Append(Header("../", $"Anarchy Online Bulletin Board - {t.Title}", nav, t.Src switch { "launch" => "From the 2001 launch forum", "prebeta" => "From the 2000 pre-beta board", _ => "" },
            Card("Anarchaeology / Forums", t.Title, ThreadFacts(t)) + "<script src=\"../mark.js\" defer></script>\n"));
        string pageNav = PageNav(t.Pages, page, p => ThreadFile(t.Key, p));
        sb.Append("<table class=\"threadnav\"><tr><td>").Append(t.Pages > 1 ? pageNav : "&nbsp;").Append("</td><td class=\"right small\">")
          .Append(older is null ? "" : $"<img src=\"../images/prev.gif\" alt=\"\"> <a href=\"{older.Key}.html\">Last Thread</a> &nbsp; ")
          .Append(newer is null ? "" : $"<a href=\"{newer.Key}.html\">Next Thread</a> <img src=\"../images/next.gif\" alt=\"\">")
          .Append("</td></tr></table>\n");
        // Only thread pages go into the search index (data-pagefind-body), titled by the thread, filterable by board and year.
        sb.Append($"<table class=\"tborder posts\" data-pagefind-body data-pagefind-meta=\"title:{Enc(t.Title)}{(page > 1 ? $" (page {page})" : "")}\">")
          .Append($"<tr class=\"thead\" data-pagefind-ignore><td class=\"author\">Author<span data-pagefind-filter=\"board:{Enc(t.Board.Shown)}\"></span>")
          .Append($"<span data-pagefind-filter=\"year:{t.First.Year}\"></span></td><td>Thread</td></tr>\n");
        int start = (page - 1) * PostsPerPage;
        if (page == 1 && firstLost) sb.Append("<tr><td colspan=\"2\" class=\"gap\">The first message of this thread wasn't saved.</td></tr>\n");
        for (int i = start; i < Math.Min(posts.Count, start + PostsPerPage); i++)
        {
            var p = posts[i];
            if (p.TryGetProperty("gap", out var gap))
                sb.Append($"<tr><td colspan=\"2\" class=\"gap\">{GapText(gap.GetInt32())}</td></tr>\n");
            string alt = i % 2 == 0 ? "alt2" : "alt1";
            string author = Str(p, "a"), userTitle = Mask(Str(p, "ut"));
            string member = MemberKey(t.Src, Str(p, "uid"), author);
            string reg = JoinMonth(member), pc = memberPosts[member].ToString(en), avatar = Avatar(member);
            string anchor = p.TryGetProperty("pid", out var pid) ? $" id=\"post{pid.GetInt64()}\"" : "";
            // the name is a heading with an id of its own, so a search lists a thread's matching posts and opens at them
            // (Pagefind cuts a page only at headings; search.js turns the h into the post's own id)
            var (nameStart, nameEnd) = anchor != "" ? ($"<h3 class=\"name\" id=\"h{pid.GetInt64()}\" data-pagefind-weight=\"1\">", "</h3>") : ("<b class=\"name\">", "</b>");
            var when = DateTime.Parse(Str(p, "d"), en);
            sb.Append($"<tr class=\"post\"{anchor}><td class=\"{alt} author\">{nameStart}<a href=\"../member/{MemberFile(member)}\">{Enc(author)}</a>{nameEnd}")
              .Append(userTitle != "" ? $"<br><span class=\"small usertitle\" data-pagefind-ignore>{Enc(userTitle)}</span>" : "")
              .Append(avatar != "" ? $"<br><img class=\"avatar\" src=\"../images/avatars/{avatar}\" alt=\"\">" : "")
              .Append(reg != "" || pc != "" ? $"<p class=\"small userinfo\" data-pagefind-ignore>{(reg != "" ? $"Registered: {Enc(reg)}<br>" : "")}{(pc != "" ? $"Posts: {Enc(pc)}" : "")}</p>" : "")
              .Append($"</td><td class=\"{alt} body\">");
            string title = Mask(Str(p, "t"));
            int icon = p.TryGetProperty("ic", out var ic) ? ic.GetInt32() : 0;
            if (title != "" || icon > 0)
                sb.Append("<div class=\"small posttitle\">").Append(icon > 0 ? $"<img src=\"../images/icons/icon{icon}.gif\" alt=\"\"> " : "").Append(title != "" ? $"<b>{Enc(title)}</b>" : "").Append("</div>");
            string body = MaskHtml(Resolve(Str(p, "h")));
            sb.Append("<div class=\"message\">").Append(body != "" ? body : "<i class=\"small\">(This post is empty in the saved copy.)</i>").Append("</div>");
            string sig = Str(p, "sig");
            if (sig != "") sb.Append("<div class=\"sig\">__________________<br>").Append(MaskHtml(Resolve(sig))).Append("</div>");
            string edit = Str(p, "edit");
            if (edit != "" && edit.Split('|') is [var by, var at])
                sb.Append($"<p class=\"small edited\"><i>Last edited by {Enc(by)} on {LongDate(DateTime.Parse(at, en))} at {DateTime.Parse(at, en):HH:mm}</i></p>");
            sb.Append($"</td></tr>\n<tr class=\"postfoot\" data-pagefind-ignore><td class=\"{alt} small date\"><img src=\"../images/posticon.gif\" alt=\"\"> {LongDate(when)} <span class=\"time\">{when:HH:mm}</span></td>")
              .Append($"<td class=\"{alt} small right\">")
              .Append($"{(anchor != "" ? $"<a href=\"#post{pid.GetInt64()}\">#{i + 1}</a>" : $"#{i + 1}")}</td></tr>\n");
        }
        if (page == t.Pages)
        {
            if (gapAfter > 0) sb.Append($"<tr><td colspan=\"2\" class=\"gap\">{(gapAfter == 1 ? "The last page of this thread wasn't saved." : $"The last {gapAfter} pages of this thread weren't saved.")}</td></tr>\n");
            if (unsaved > 0) sb.Append($"<tr><td colspan=\"2\" class=\"gap\">{(unsaved == 1 ? "One more message in this thread is named on the saved pages, but its text wasn't saved." : $"{unsaved} more messages in this thread are named on the saved pages, but their text wasn't saved.")}</td></tr>\n");
            if (later > 0) sb.Append($"<tr><td colspan=\"2\" class=\"gap\">This thread continued after 2003; its {later:N0} later {(later == 1 ? "reply isn't" : "replies aren't")} part of this archive.</td></tr>\n");
        }
        sb.Append("</table>\n");
        sb.Append($"<table class=\"threadnav\"><tr><td>{(t.Pages > 1 ? pageNav : "&nbsp;")}</td><td class=\"right small\">")
          .Append(saved != "" ? $"<a href=\"{Enc(saved)}\">The saved copy</a> ({SourceName(t.Src)})" : SourceName(t.Src))
          .Append("</td></tr></table>\n");
        sb.Append(Footer("../"));
        Write($"thread/{ThreadFile(t.Key, page)}", sb.ToString());
        threadPages++;
    }
}
Console.WriteLine($"{threadPages} thread pages, {boards.Sum(b => (b.Threads.Count + ThreadsPerPage - 1) / ThreadsPerPage)} thread-list pages");

// Member profiles, opened by the name on each post: as the 2002 forum's profile page, with their posts in
// this archive and the threads they started. They aren't in the search index.
foreach (var (member, count) in memberPosts)
{
    var me = latest[member];
    var sb = new StringBuilder();
    sb.Append(Header("../", $"Anarchy Online Bulletin Board - Profile for {me.Name}",
        $"<a href=\"../index.html\">Anarchy Online Bulletin Board</a> &gt; Profile for {Enc(me.Name)}", "", Card("Anarchaeology / Forums", $"Profile for {me.Name}", ArchiveSummary)));
    string avatar = Avatar(member);
    sb.Append($"<table class=\"tborder profile\"><tr class=\"thead\"><td colspan=\"2\" class=\"left\">Profile for {Enc(me.Name)}</td></tr>\n")
      .Append($"<tr><td class=\"alt1 left label\">Date Registered</td><td class=\"alt2 left\">{JoinMonth(member)}</td></tr>\n")
      .Append(me.Title != "" ? $"<tr><td class=\"alt1 left label\">Status</td><td class=\"alt2 left\">{Enc(me.Title)}</td></tr>\n" : "")
      .Append($"<tr><td class=\"alt1 left label\">Total Posts</td><td class=\"alt2 left\">{count}</td></tr>\n")
      .Append(avatar != "" ? $"<tr><td class=\"alt1 left label\">Avatar</td><td class=\"alt2 left\"><img src=\"../images/avatars/{avatar}\" alt=\"\"></td></tr>\n" : "")
      .Append("</table>\n<br>\n");
    var mine = started.GetValueOrDefault(member) ?? [];
    if (mine.Count == 0) sb.Append($"<p class=\"small\">No threads started by {Enc(me.Name)} were saved.</p>\n");
    else
    {
        sb.Append($"<table class=\"tborder threads\"><tr class=\"thead\"><td colspan=\"2\" class=\"left\">Threads started by {Enc(me.Name)} ({mine.Count:N0})</td>")
          .Append("<td class=\"starter\">Forum</td><td class=\"num\">Replies</td><td>Started</td></tr>\n");
        foreach (var t in mine.OrderByDescending(t => t.First))
            sb.Append($"<tr><td class=\"alt1 icon\"><img src=\"../images/{(t.Posts > 15 ? "hotfolder" : "folder")}.gif\" alt=\"\"></td>")
              .Append($"<td class=\"alt2 left title\"><a href=\"../thread/{t.Key}.html\">{Enc(t.Title)}</a>")
              .Append($"<br class=\"mobile\"><span class=\"mobile small\">{Enc(t.Board.Shown)}, {LongDate(t.First)}</span></td>")
              .Append($"<td class=\"alt1 starter forum\"><a href=\"../forum/{t.Board.Slug}.html\">{Enc(t.Board.Shown)}</a></td><td class=\"alt2 num\">{t.Posts - 1:N0}</td>")
              .Append($"<td class=\"alt1 lastpost\"><span class=\"small\">{LongDate(t.First)}</span></td></tr>\n");
        sb.Append("</table>\n");
    }
    sb.Append(Footer("../"));
    Write($"member/{MemberFile(member)}", sb.ToString());
}
Console.WriteLine($"{memberPosts.Count} member pages");

// About this archive, and the search page (its index, pagefind/, is made after the build by Pagefind)
Write("about.html", About());
// The random button: a page that sends the reader to a random thread. The thread list is in the page itself, so
// it costs nothing until someone clicks.
Write("random.html", Header("", "Anarchy Online Bulletin Board - Random thread",
    "<a href=\"index.html\">Anarchy Online Bulletin Board</a> &gt; Random thread", "", Card("Anarchaeology / Forums", "Random thread", ArchiveSummary)) + $"""
    <p id="random-note">Picking a random thread...</p>
    <script>
    const keys = "{string.Join(' ', threads.Select(t => t.Key))}".split(" ");
    location.replace("thread/" + keys[Math.floor(Math.random() * keys.length)] + ".html");
    </script>
    <noscript><p>The random thread needs JavaScript. <a href="index.html">Back to the board list</a></p></noscript>

    """ + Footer(""));
Write("search.html", Header("", "Anarchy Online Bulletin Board - Search",
    "<a href=\"index.html\">Anarchy Online Bulletin Board</a> &gt; Search", "", Card("Anarchaeology / Forums", "Search", ArchiveSummary)) + """
    <link href="pagefind/pagefind-ui.css" rel="stylesheet">
    <div id="search" data-post="post"></div>
    <script src="pagefind/pagefind-ui.js"></script>
    <script src="search.js"></script>

    """ + Footer(""));
// The page GitHub Pages shows for an address that doesn't exist: the forum's own 2002 error message ("vBulletin
// Message"). It can be served at any depth, so its links start from the site's path (/forums/ for the forums repo).
{
    string site = siteName != "" ? "/" + siteName + "/" : "/";
    string webmaster = repo != "" ? $"<a href=\"{Enc(repo)}/issues\">webmaster</a>" : "webmaster";
    Write("404.html", Header(site, "Anarchy Online Bulletin Board",
        $"<a href=\"{site}index.html\">Anarchy Online Bulletin Board</a>", "") + $"""
        <table class="tborder message"><tr class="thead"><td class="left">vBulletin Message</td></tr>
        <tr><td class="alt1 left">Invalid thread specified. If you followed a valid link, please notify the {webmaster}</td></tr></table>

        """ + Footer(site));
}

// Every thread in one file, for agents and other tools (the search page needs scripts): one row per thread, oldest
// first, linked from About this archive and llms.txt. Sorted by date and number, not by the board lists' order, so
// threads whose last posts share a minute don't swap places between builds. AGENTS.md explains the columns.
{
    string siteUrl = siteName != "" ? "https://anarchaeology.github.io/" + siteName + "/" : "";
    var csv = new StringBuilder("thread,url,category,board,title,starter,first_post,last_post,last_poster,posts,missing,later_replies,source,saved_copy\n");
    foreach (var t in threads.OrderBy(t => t.First).ThenBy(t => t.Key.Length).ThenBy(t => t.Key, StringComparer.Ordinal))
        csv.AppendJoin(',', new[] {
            t.Key, $"{siteUrl}thread/{t.Key}.html", t.Board.Category, t.Board.Shown, t.Title, t.StarterUnknown ? "" : t.Starter,
            t.First.ToString("yyyy-MM-dd HH:mm", en), t.Last.ToString("yyyy-MM-dd HH:mm", en), t.LastAuthor,
            t.Posts.ToString(en), t.Missing ? "yes" : "no", t.Later.ToString(en), t.Src, t.SavedCopy }.Select(CsvField)).Append('\n');
    Write("data/threads.csv", csv.ToString());
}

// Remove pages from earlier builds that weren't written this time
int removed = 0;
foreach (string dir in new[] { "forum", "thread", "member" })
{
    string full = Path.Combine(siteDir, dir);
    if (!Directory.Exists(full)) continue;
    foreach (var file in Directory.EnumerateFiles(full, "*.html"))
        if (!written.Contains(Path.GetFullPath(file))) { File.Delete(file); removed++; }
}
if (removed > 0) Console.WriteLine($"removed {removed} pages from an earlier build");
long bytes = Directory.EnumerateFiles(siteDir, "*", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar)).Sum(f => new FileInfo(f).Length);
Console.WriteLine($"site: {bytes / 1048576.0:N0} MB");
return 0;

// ---- Helpers ----
// Links to threads and posts we have point at our pages; links to ones left out (the off-topic board, posts after
// 2003) become plain text.
string Resolve(string html) => goneRx.Replace(linkRx.Replace(html, m =>
{
    if (m.Groups[2].Value == "img/") return $"{m.Groups[1].Value}=\"../images/";
    if (m.Groups[3].Success)
    {
        string key = movedTo.GetValueOrDefault(m.Groups[3].Value, m.Groups[3].Value);
        return threadByKey.ContainsKey(key) ? $"{m.Groups[1].Value}=\"{key}.html" : $"{m.Groups[1].Value}=\"@gone";
    }
    var pid = long.Parse(m.Groups[4].Value);
    return postPage.TryGetValue(pid, out var at) ? $"{m.Groups[1].Value}=\"{ThreadFile(at.Key, at.Page)}#post{pid}" : $"{m.Groups[1].Value}=\"@gone";
}), "$1");

string LastPostCell(ThreadInfo t, string threadDir) =>
    $"<span class=\"small\">{LongDate(t.Last)} <span class=\"time\">{t.Last:HH:mm}</span><br>by <b>{Enc(t.LastAuthor)}</b></span> " +
    $"<a href=\"{threadDir}{ThreadFile(t.Key, t.Pages)}\"><img src=\"{(threadDir.StartsWith("..") ? "../" : "")}images/lastpost.gif\" alt=\"Go to last post\"></a>";

// Used only on the About page; the boards themselves carry no notes, so they read as they did in 2002.
string CoverageNote(Board b)
{
    if (b.Aug2002 == 0) return "";
    int saved = b.Threads.Count(t => t.First < new DateTime(2002, 8, 19));
    if (saved >= b.Aug2002 / 2) return "";
    return b.Threads.Count == 0
        ? $"This board had {b.Aug2002:N0} threads in August 2002. None of them were saved."
        : $"This board had {b.Aug2002:N0} threads in August 2002; only {saved:N0} from then were saved.";
}

static string GapText(int pages) => pages == 1 ? "A page of this thread (up to 20 posts) wasn't saved." : $"{pages} pages of this thread weren't saved.";

static string SourceName(string src) => src switch
{
    "archive" => "Funcom's forum archive, saved by the Wayback Machine in 2025",
    "live" => "saved by the Wayback Machine while the forum was live",
    "prebeta" => "the 2000 pre-beta board, saved by the Wayback Machine",
    _ => "the 2001 launch forum, saved by the Wayback Machine",
};

// Members by forum number (the archive and the live forum share them); by name when a page didn't say. The launch
// forum and the 2000 pre-beta board had their own accounts, and their pages give names only, so their members go by
// name.
string MemberKey(string src, string uid, string author) =>
    src is not ("launch" or "prebeta") && uid != "" ? uid : accountByName.TryGetValue(author, out var account) ? account : "name:" + author.ToLowerInvariant();

// A member's profile page: their forum number, or for members known only by name, a short code made from the name
static string MemberFile(string member) => (member.StartsWith("name:")
    ? "n" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(member)))[..10].ToLowerInvariant() : member) + ".html";

// One join month per member, on all their posts and their profile; a saved month later than their first post here
// (accounts re-made after 2003, seen on pages saved later) gives way to the first post's month.
string JoinMonth(string member)
{
    var jn = joined.TryGetValue(member, out var forum) ? forum : joinedPrebeta[member];
    var firstMonth = new DateTime(jn.First.Year, jn.First.Month, 1);
    return (jn.Saved <= firstMonth ? jn.Saved : firstMonth).ToString("MMM yyyy", en);
}

// A member's last recorded avatar among the forum's saved avatar pictures
string Avatar(string member) => lastAvatar.TryGetValue(member, out var a) ? a.Avatar : "";

static string ThreadFile(string key, int page) => page <= 1 ? $"{key}.html" : $"{key}-{page}.html";

static string PageNav(int pages, int current, Func<int, string> href)
{
    if (pages <= 1) return "";
    var sb = new StringBuilder($"<span class=\"small\">Pages ({pages}): ");
    if (current > 3) sb.Append($"<a href=\"{href(1)}\">&laquo; First</a> ... ");
    if (current > 1) sb.Append($"<a href=\"{href(current - 1)}\">&laquo;</a> ");
    for (int p = Math.Max(1, current - 2); p <= Math.Min(pages, current + 2); p++)
        sb.Append(p == current ? $"<b>[{p}]</b> " : $"<a href=\"{href(p)}\">{p}</a> ");
    if (current < pages) sb.Append($"<a href=\"{href(current + 1)}\">&raquo;</a> ");
    if (current < pages - 2) sb.Append($"... <a href=\"{href(pages)}\">Last &raquo;</a>");
    return sb.Append("</span>").ToString();
}

static string LongDate(DateTime d)
{
    int day = d.Day;
    string suffix = day is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
    return $"{d.ToString("MMMM", CultureInfo.InvariantCulture)} {day}{suffix}, {d.Year}";
}

static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Typed(v.GetString() ?? "") : "";

// Text as its writers typed it. Funcom's archive (and some older pages) kept Windows punctuation (’ “ ” … – — ™) as
// the control characters U+0080-U+009F, which browsers don't show; they map back exactly. A replacement character (�)
// is shown as it is: between two letters it isn't always an apostrophe (Exupéry, "one…you", "it´s"), so what it was
// has to come from the saved page's own bytes.
static string Typed(string s)
{
    const string Windows = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008DŽ\u008F\u0090‘’“”•–—˜™š›œ\u009DžŸ";
    return s.Any(c => c is >= '\u0080' and <= '\u009f')
        ? string.Concat(s.Select(c => c is >= '\u0080' and <= '\u009f' ? Windows[c - 0x80] : c)) : s;
}

// Personal e-mail addresses are masked (owner, 3 Dec 2026, as on the Timeline's forum); Funcom's own stay. In text and
// titles an address becomes "[e-mail address removed]", inside a link's or picture's address just "removed".
static bool OwnMail(string a)
{
    var s = a.ToLowerInvariant().TrimEnd('.');
    int at = s.IndexOf('@');
    string who = s[..at], dom = s[(at + 1)..];
    return OwnDomainRx.IsMatch(dom) || who is "support" or "funcom";
}
// Not a person's address: a file name ("w32.sircam.worm@mm.html", a virus page), a role-play address in the game's world
// ("…@eco.omni-tech.com.rk", "…@weekendwarrior.atlantean") or a placeholder ("null@null.null")
static bool NotAddress(string a) => NotAddressRx.IsMatch(a);
static string Mask(string t, string with = Program.Masked) =>
    t.Contains('@') ? EmailRx.Replace(t, m => OwnMail(m.Value) || NotAddress(m.Value) ? m.Value : with) : t;
// A post's HTML: the text between tags, and in a tag the address of a link or picture and its other attributes
static string MaskHtml(string h) => !h.Contains('@') ? h
    : Regex.Replace(h, @"<[^>]*>|[^<]+", m => m.Value[0] == '<' ? MaskTag(m.Value) : Mask(m.Value));
static string MaskTag(string tag)
{
    var sb = new StringBuilder();
    int last = 0;
    foreach (Match a in UrlAttrRx.Matches(tag))
    {
        sb.Append(Mask(tag[last..a.Index])).Append(a.Groups[1].Value).Append(Mask(a.Groups[2].Value, "removed")).Append(a.Groups[3].Value);
        last = a.Index + a.Length;
    }
    return sb.Append(Mask(tag[last..])).ToString();
}

// A thread's posts, each once: the Wayback Machine sometimes saved one page under several page numbers, which
// repeated its posts (and the note about missing pages in front of them).
static List<JsonElement> UniquePosts(JsonElement thread)
{
    var seen = new HashSet<long>();
    return thread.GetProperty("posts").EnumerateArray()
        .Where(p => !p.TryGetProperty("pid", out var pid) || seen.Add(pid.GetInt64())).ToList();
}
static string Enc(string s) => WebUtility.HtmlEncode(s);
static string CsvField(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

static IEnumerable<string> ReadLines(string path)
{
    using var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8);
    while (reader.ReadLine() is { } line) if (line.Length > 0) yield return line;
}

// The way back to the rest of Anarchaeology, small, above the top buttons, in the forum's own colours (owner, 3 Dec
// 2026). "Forums" links to the front page except on the front page itself.
static string SiteLine(string root, string title) =>
    "<p class=\"site\"><a href=\"/\"><img src=\"/logo.png\" alt=\"\">Anarchaeology</a> / " +
    (root == "" && title == "Anarchy Online Bulletin Board" ? "Forums" : $"<a href=\"{root}index.html\">Forums</a>") + "</p>";

// What a link shows when shared (Discord, Reddit, forums), mirroring the site's headers (owner, 3 Dec 2026): the small
// line says where in Anarchaeology it is, the title names the page, the description says what it is (a thread's facts,
// never its posts' words), with the site's logo. The theme-color is the card's stripe, the same as on the rest of the
// site: the bright edge of the logo's lower flame (owner, 8 Dec 2026). A phone's browser may tint its address bar with
// it too, which the owner was fine with.
static string Card(string site, string title, string desc) =>
    $"<meta name=\"description\" content=\"{Enc(desc)}\">\n<meta property=\"og:type\" content=\"website\">\n" +
    $"<meta property=\"og:site_name\" content=\"{Enc(site)}\">\n<meta property=\"og:title\" content=\"{Enc(title)}\">\n" +
    $"<meta property=\"og:description\" content=\"{Enc(desc)}\">\n<meta property=\"og:image\" content=\"https://anarchaeology.github.io/logo.png\">\n" +
    "<meta name=\"twitter:card\" content=\"summary\">\n<meta name=\"theme-color\" content=\"#c46a2c\">\n";
// Points AI agents to llms.txt from the head, the way Photos, Theory and Timeline do: on the board list and About this
// archive only, not on every board, thread and member page. The owner's final decision (7 Dec 2026): don't suggest
// adding it to the other pages.
static string AgentsLink() =>
    "<link rel=\"alternate\" type=\"text/plain\" href=\"llms.txt\" title=\"For AI agents: where the data is\">\n";
static string ThreadFacts(ThreadInfo t)
{
    string date = $"{t.First.Day} {t.First.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
    // A thread whose first message wasn't saved names no starter and no start date (code review, 3 Dec 2026)
    string facts = t.StarterUnknown
        ? $"In {t.Board.Shown}, {date}, {Saved(t.Posts)}"
        // a thread not saved whole says how many posts were saved, not a reply count (owner, 3 Dec 2026)
        : $"Started by {t.Starter} in {t.Board.Shown} on {date}, " + (t.PartlySaved ? Saved(t.Posts) :
            t.Posts <= 1 ? "no replies" : t.Posts == 2 ? "1 reply" : $"{t.Posts - 1:N0} replies");
    return facts + ". From Funcom's Anarchy Online forums of 2000\u20132003.";
}
static string Saved(int posts) => (posts == 1 ? "1 post" : $"{posts:N0} posts") + " saved";

static string Header(string root, string title, string nav, string badge, string head = "") => $"""
    <!doctype html>
    <html lang="en">
    <head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <title>{WebUtility.HtmlEncode(title)}</title>
    <link rel="stylesheet" href="{root}style.css">
    <link rel="icon" href="{root}images/vb_bullet.gif">
    {head}</head>
    <body>
    <div class="page">
    <table class="top"><tr>
    <td class="logo"><a href="{root}index.html"><img src="{root}images/anarchytheme/logos/aologo.jpg" alt="Anarchy Online Bulletin Board"></a></td>
    <td class="toplinks">{SiteLine(root, title)}<a href="{root}about.html"><img src="{root}images/top_faq.gif" alt="About this archive" title="About this archive"></a> <a href="{root}search.html"><img src="{root}images/top_search.gif" alt="Search" title="Search"></a> <a href="{root}index.html"><img src="{root}images/top_home.gif" alt="Home" title="Home"></a> <a href="{root}random.html"><img src="{root}images/top_random.png" alt="Random thread" title="Random thread"></a></td>
    </tr></table>
    <div class="content">
    {(nav != "" ? $"<div class=\"navbar\"><img src=\"{root}images/vb_bullet.gif\" alt=\"\"> <b>{nav}</b>{(badge != "" ? $" <span class=\"small badge\">{badge}</span>" : "")}</div>\n" : "")}
    """;

static string Footer(string root) => $"""
    <p class="small tz">All times are GMT.</p>
    </div>
    <p class="footer"><b>&lt; <a href="/">Anarchaeology</a> - <a href="{root}about.html">About this archive</a>{(RepoUrl != "" ? $" - <a href=\"{Enc(RepoUrl)}\">GitHub</a>" : "")} &gt;</b></p>
    <p class="footer small">The Anarchy Online forums of 2000-2003, rebuilt from copies saved by the Internet Archive's Wayback Machine.<br>
    Not affiliated with Funcom. Anarchy Online is a trademark of Funcom. The posts are their writers' own.</p>
    </div>
    </body>
    </html>

    """;

string About()
{
    int archive = threads.Count(t => t.Src == "archive"), live = threads.Count(t => t.Src == "live"), launch = threads.Count(t => t.Src == "launch");
    var prebeta = threads.Where(t => t.Src == "prebeta").ToList();
    string issues = repo != "" ? $"<a href=\"{Enc(repo)}/issues\">open an issue</a>" : "get in touch";
    var missing = boards.Where(b => b.Aug2002 > 0 && CoverageNote(b) != "").Select(b => $"{Enc(b.Name)} ({b.Aug2002:N0})");
    return Header("", "Anarchy Online Bulletin Board - About this archive",
        "<a href=\"index.html\">Anarchy Online Bulletin Board</a> &gt; About this archive", "", Card("Anarchaeology / Forums", "About this archive", ArchiveSummary) + AgentsLink()) + $"""
        <div class="about">
        <h2>About this archive</h2>
        <p>Funcom ran the official Anarchy Online forums from before the game's launch in June 2001. Years later the old
        forum became a read-only archive at forums-archive.anarchy-online.com, which went offline in 2025. This site
        rebuilds the forum's first years, from before the beta in 2000, through the beta in May 2001 and on to the
        end of 2003, out of the copies the Internet
        Archive's <a href="https://web.archive.org/">Wayback Machine</a> saved, and shows them the way the forum
        looked in 2002.</p>

        <h3>Where the threads come from</h3>
        <ul>
        <li><b>Funcom's forum archive</b>, saved by the Wayback Machine in 2025: {archive:N0} threads.</li>
        <li><b>The live forum</b>: {live:N0} threads the Wayback Machine saved from the forum itself, mostly while it
        was in use and some years later, that Funcom's archive didn't keep. Pages saved by 2004 keep the signatures
        people used at the time.</li>
        <li><b>The 2001 launch forum</b> (aoforums.funcom.com, frozen in September 2001): {launch:N0} threads, from the
        beta in May 2001 to that September. The Wayback Machine saved very little of it; it had 34,458 threads.</li>
        <li><b>The pre-beta board</b> on Funcom's Anarchy Online site (www.anarchy-online.com/community/bulletinboard/),
        in 2000, a year before the game's launch: {prebeta.Count:N0} threads with {prebeta.Sum(t => t.Posts):N0} posts.
        Only the copies saved in May 2000 show the messages' text, from 22-24 April 2000; copies saved later show the
        messages empty.</li>
        </ul>
        <p>Every thread links to the saved copy it was rebuilt from.</p>

        <h3>How the boards are arranged</h3>
        <p>Every thread is shown on the board list of August 2002. Threads from the launch forum, and from the boards
        Funcom introduced in February 2003, are placed on the 2002 board that matches: the 2003 Atlantean and Rimor
        "Buzz" boards on Role-Playing, which they replaced; the Profession Academies on their professions; New Arrivals on
        Beginners' Corner; Knowledge Database on The World of Rubi-Ka; Tech Help on Other Technical Issues; and so on.
        Shade and Keeper, the professions added with Shadowlands in 2003, have boards of their own. The launch forum's
        General board was sorted thread by thread. The pre-beta board of 2000 is last, under Before the Beta.</p>

        <h3>What didn't survive</h3>
        <ul>
        <li>Most of the launch forum, and some whole boards, which Funcom's archive didn't keep. Their sizes in
        August 2002: {string.Join(", ", missing)}.</li>
        <li>Much of 2003. After the forum was reorganized in February 2003, Funcom's archive kept only part of the new
        boards.</li>
        <li>Pages here and there that the Wayback Machine never saved; threads say where.</li>
        <li>Replies written after 2003 to these threads are left out.</li>
        <li>Pictures and sites. Pictures in posts link to the <a href="https://anarchaeology.github.io/photos/">Anarchaeology</a>
        gallery when it has them, or else to the Wayback Machine's saved copy; pictures it never saved are left as plain
        text. Links to other sites go to the Wayback Machine as of the post's date, though it didn't save every page.
        Links to the item databases of the time (AODB, Anarchy Mainframe, antiguardians.org, HackersQuest) go to the
        same item on <a href="https://auno.org/">auno.org</a>, which still uses the game's item numbers; it shows
        each item as it is today. Links to characters' pages on Funcom's site go to people.anarchy-online.com, which
        shows the characters that still exist.
        The archive's signatures, from later years, are left out.</li>
        </ul>

        <h3>Notes</h3>
        <ul>
        <li>The off-topic boards (Non-AO Related, and in 2003 Reet's Retreat) were read thread by thread: the ones
        about the game are here, on Non-AO Related; people's personal chatter is left out on purpose.</li>
        <li>Times are GMT, as the forum showed them in 2002.</li>
        <li>Under each name, as on the forum: the member's avatar, the last one the saved pages show for them;
        "Registered", the month they joined as the forum showed it, or the month of their first post here where no
        saved page shows it; and "Posts", how many of their posts are in this archive. That is fewer than the forum
        counted, since some boards and threads didn't survive. Each name opens the member's profile, with the threads
        they started.</li>
        <li>Funcom's archive put runs of underscores in front of many names ("_____________Garnock"); they're shown
        without, as the forum showed them.</li>
        <li>Every thread is listed in one file, <a href="data/threads.csv">threads.csv</a>, with its board, title,
        starter, dates, number of posts and saved copy, for searching or counting them.</li>
        </ul>

        <h3>Removal</h3>
        <p>The posts are their writers' own. If you wrote something here and want it taken down, {issues}.</p>
        <p>Not affiliated with Funcom. Anarchy Online is a trademark of Funcom.</p>
        </div>

        """ + Footer("");
}

sealed class Board(string category, string name, string description, int aug2002, string later)
{
    public string Category = category, Name = name, Description = description, Later = later;
    // Profession boards also carry the name they got in February 2003: "Martial Artist (Dojo)"
    public string Shown => Later == "" ? Name : $"{Name} ({Later})";
    public int Aug2002 = aug2002, PostCount;
    public List<ThreadInfo> Threads = [];
    public string Slug => Regex.Replace(Name.ToLowerInvariant().Replace("'", ""), "[^a-z0-9]+", "-").Trim('-');
}

sealed class ThreadInfo
{
    public string Key = "", Src = "", Title = "", Starter = "", LastAuthor = "";
    public Board Board = null!;
    public int Posts, Pages, Icon;
    public string SavedCopy = "";   // the Wayback Machine copy it was rebuilt from
    public int Later;               // replies after 2003, left out
    public bool Missing;            // a page, the first message or (pre-beta) a named message wasn't saved
    public bool StarterUnknown, PartlySaved;   // PartlySaved: pages lost or replies after 2003 left out, so Posts isn't the thread's own count   // the first message (or the whole first page) wasn't saved: Starter and First are the first saved post's
    public DateTime First, Last;
}

partial class Program
{
    static string RepoUrl = "";   // --repo: the footer's GitHub link (none without it)
    const string Masked = "[e-mail address removed]";
    static readonly Regex EmailRx = new(@"[\w.+-]+@(?:[\w-]+(?:\.[\w-]+)+|(?:hotmail|yahoo|aol|msn)\b)");   // also "name@aol", written without the .com
    static readonly Regex OwnDomainRx = new(@"(?:^|\.)(?:funcom\.\w+|anarchy-?online\.com|ageofconan\.com)$");
    static readonly Regex NotAddressRx = new(@"\.(?:s?html?|php\d?|aspx?|jsp|cgi|jpe?g|gif|png|bmp|txt|exe|zip|rk|atlantean|null|xxx)$", RegexOptions.IgnoreCase);
    static readonly Regex UrlAttrRx = new(@"(\s(?:href|src)="")([^""]*)("")", RegexOptions.IgnoreCase);

    const string Robots = """
        # Anarchy Online forum archive: search engines and AI assistants fetching a page for someone are welcome.
        # Crawlers that collect AI training data are asked to stay out. (Crawlers read the domain's robots.txt, which
        # the anarchaeology.github.io repository serves; this copy matches it.)
        User-agent: GPTBot
        User-agent: ClaudeBot
        User-agent: anthropic-ai
        User-agent: CCBot
        User-agent: Google-Extended
        User-agent: Applebot-Extended
        User-agent: Meta-ExternalAgent
        User-agent: FacebookBot
        User-agent: Bytespider
        User-agent: cohere-ai
        User-agent: cohere-training-data-crawler
        User-agent: AI2Bot
        User-agent: Diffbot
        User-agent: Omgilibot
        User-agent: ImagesiftBot
        User-agent: PanguBot
        User-agent: Timpibot
        Disallow: /

        User-agent: *
        Allow: /

        """;

    // what a shared link to an archive page says when nothing more particular fits (Card)
    const string ArchiveSummary = "Funcom's official Anarchy Online forums from 2000 to 2003, rebuilt from the Wayback Machine the way they looked in 2002.";
    // The 2002 forum: brown page, gold text, orange links, black-bordered tables, Verdana.
    const string Css = """
        :root { color-scheme: dark; }
        html { -webkit-text-size-adjust: 100%; }
        body { margin: 0; background: #574544; color: #ffcc66; font: 13px Verdana, Arial, Helvetica, sans-serif; }
        a:link, a:visited, a:active { color: #ff9933; }
        a:hover { color: #ffffcc; }
        img { border: 0; }
        .small { font-size: 10px; }
        .right { text-align: right; }
        .left { text-align: left; }
        .page { width: 95%; margin: 10px auto; }
        table { border-collapse: separate; }
        .top { width: 100%; border-spacing: 0; }
        .top td { padding: 0; }
        .top .toplinks { text-align: right; vertical-align: bottom; white-space: nowrap; padding: 0 6px 4px 0; }
        .top .site { margin: 0 0 6px; font-size: 11px; }
        .top .site a { text-decoration: none; }
        .top .site a:hover { text-decoration: underline; }
        .top .site img { width: 16px; height: 16px; vertical-align: -3px; margin-right: 4px; }
        .content { padding: 10px; }
        .navbar { margin: 4px 0 10px; }
        .navbar img { vertical-align: middle; }
        .badge { margin-left: 6px; }
        .welcome { width: 100%; border-spacing: 0; }
        .welcome td { padding: 2px; vertical-align: top; }
        .welcome hr, .about hr { border: 0; border-top: 1px solid #333333; }
        .tborder { width: 100%; background: #000; border-spacing: 1px; }
        .tborder td { padding: 4px; text-align: center; }
        .tborder td.left, .tborder td.body, .tborder td.author, .tborder td.gap { text-align: left; }
        .tborder td.right { text-align: right; }
        .thead td { background: #666666; color: #fff; font-size: 10px; font-weight: bold; white-space: nowrap; }
        .cat td { background: #333333; color: #fff; text-align: left !important; }
        .alt1 { background: #574544; }
        .alt2 { background: #504040; }
        .wide { width: 80%; }
        .icon { width: 1%; }
        .num { white-space: nowrap; }
        .note { color: #e0b070; font-style: italic; }
        .lastpost { white-space: nowrap; text-align: right !important; }
        .lastpost img { vertical-align: middle; }
        .time { color: #ffcc66; }
        .boarddesc { margin: -4px 0 10px; }
        .pagenav { text-align: right; margin: 6px 0; }
        .threadnav { width: 100%; border-spacing: 0; margin: 4px 0; }
        .threadnav td { padding: 2px 0; }
        .title { width: 70%; }
        .mobile { display: none; }
        .posts .author { width: 175px; vertical-align: top; }
        .posts .body { vertical-align: top; }
        .posts .name { font-size: 13px; }
        h3.name { display: inline; margin: 0; font-weight: bold; }
        .posts mark { background: #ff9933; color: #000; }
        .posts .name a { color: inherit; text-decoration: none; }
        .posts .name a:hover { text-decoration: underline; }
        .avatar { margin-top: 4px; }
        .userinfo { margin: 8px 0 0; }
        .posttitle { margin-bottom: 8px; }
        .posttitle img { vertical-align: middle; }
        .message { overflow-wrap: anywhere; }
        .message blockquote { margin: 10px 40px; }
        .message blockquote hr { border: 0; border-top: 1px solid #333333; }
        .message pre { white-space: pre-wrap; margin: 0; font: 12px "Courier New", monospace; }
        .message .center { text-align: center; }
        .message .right { text-align: right; }
        .smilie { vertical-align: middle; }
        .sig { margin-top: 12px; overflow-wrap: anywhere; }
        .edited { margin: 12px 0 0; }
        .postfoot td { height: 16px; white-space: nowrap; }
        .postfoot img { vertical-align: middle; }
        .profile .label { width: 175px; white-space: nowrap; }
        .message { margin: 30px 0; }
        .message .thead td { font-size: 13px; }
        .threads .forum { white-space: nowrap; }
        .gap { background: #333333; color: #fff; font-style: italic; }
        .tz { margin-top: 10px; }
        .footer { text-align: center; }
        .pagefind-ui { --pagefind-ui-scale: .85; --pagefind-ui-primary: #ff9933; --pagefind-ui-text: #ffcc66;
          --pagefind-ui-background: #504040; --pagefind-ui-border: #000; --pagefind-ui-tag: #333333;
          --pagefind-ui-border-width: 1px; --pagefind-ui-border-radius: 0; --pagefind-ui-font: Verdana, Arial, Helvetica, sans-serif; }
        .pagefind-ui mark { background: none; color: #ffffcc; font-weight: bold; }
        .pagefind-ui__result-link { color: #ff9933 !important; }
        /* a little tighter, Clear as plain text in the box, no frame round the filters (Pagefind's own stylesheet loads after
           this one, so these go through #search) */
        #search .pagefind-ui { --pagefind-ui-scale: .75; }
        #search .pagefind-ui__search-clear { background: none; border: 0; box-shadow: none; color: #ffcc66; font: 11px Verdana, Arial, sans-serif;
          height: calc(64px * var(--pagefind-ui-scale) - 4px); top: 2px; right: 2px; padding: 0 10px; cursor: pointer; }
        #search .pagefind-ui__search-clear:hover { color: #ffffcc; text-decoration: underline; }
        #search .pagefind-ui__search-input::placeholder { color: #cfb38a; opacity: 1; }
        #search fieldset.pagefind-ui__filter-panel { border: 0; padding: 0; margin: 0; }
        #search .pagefind-ui__drawer { gap: 12px 24px; }
        #search .pagefind-ui__results-area { margin-top: 10px; }
        #search .pagefind-ui__message { height: auto; padding: 0; margin: 4px 0 8px; }
        #search .pagefind-ui__result { padding: 7px 0; }
        #search .pagefind-ui__result-title { margin: 0 0 3px; }
        #search .pagefind-ui__result-excerpt { margin: 0; }
        .about { max-width: 760px; line-height: 1.5; }
        .about h2 { font-size: 16px; }
        .about h3 { font-size: 13px; margin-top: 20px; }
        @media (max-width: 700px) {
          .page { width: auto; margin: 0; }
          .content { padding: 8px 6px; }
          .top .logo img { width: 100%; max-width: 380px; height: auto; display: block; }
          .top .toplinks { padding: 4px; }
          .tborder td.num, .tborder td.starter, .thead .num, .thead .starter { display: none; }
          .tborder td.lastpost { white-space: normal; }
          .threads .lastpost, .threads .thead td:last-child { display: none; }
          .threads .icon { display: none; }
          .threads .thead td:first-child { text-align: left; }
          .mobile { display: inline; }
          .wide { width: auto; }
          .posts, .posts tbody, .posts tr, .posts td { display: block; width: auto !important; }
          .posts .thead { display: none; }
          .posts .author { border-bottom: 1px solid #000; }
          .posts .author .avatar, .posts .userinfo { display: none; }
          .posts .author br { display: none; }
          .posts .usertitle { margin-left: 6px; }
          .postfoot { display: flex !important; }
          .postfoot td { flex: 1; }
          .message blockquote { margin: 8px 12px; }
        }
        """;
}
