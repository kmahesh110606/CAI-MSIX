"""Per-user local file index for CAI quick search. Input and output are JSON."""
import datetime as dt
import difflib
import json
import os
import re
import sqlite3
import stat
import sys
import time
import zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

TEXT = {".txt", ".md", ".csv", ".log", ".rst", ".py", ".cs", ".js", ".ts", ".css", ".html", ".json", ".yaml", ".yml"}
SKIP = {".git", ".svn", "node_modules", "__pycache__", ".venv", "appdata"}
GROUPS = {"pdf": [".pdf"], "document": [".docx", ".pdf", ".txt", ".md"], "spreadsheet": [".xlsx", ".xls", ".csv"], "image": [".png", ".jpg", ".jpeg", ".webp", ".bmp"], "photo": [".jpg", ".jpeg", ".png", ".heic"], "presentation": [".pptx", ".ppt"], "code": [".py", ".cs", ".js", ".ts", ".cpp"], "folder": ["folder"]}
STOP = set("a an the find search show me please look for my of in on files file named called that with contains containing about were was updated modified last this from yesterday today week month recently recent mentions mention where which on at is are some any get show give containing include includes discussing i wrote text words word has have all whose content says and".split())

def excerpt(path, ext):
    try:
        if ext in TEXT:
            with open(path, "rb") as stream:
                return stream.read(65536).decode("utf-8-sig", "replace")
        if ext == ".pdf":
            import pymupdf
            with pymupdf.open(path) as doc:
                return "\n".join(page.get_text()[:16000] for page in (doc[i] for i in range(min(8, len(doc)))))[:65536]
        if ext == ".docx":
            with zipfile.ZipFile(path) as archive:
                if archive.getinfo("word/document.xml").file_size <= 2000000:
                    return " ".join(ET.fromstring(archive.read("word/document.xml")).itertext())[:65536]
    except Exception:
        pass
    return ""

CLOUD_RECALL = 0x1000 | 0x40000 | 0x400000
SYSTEM_DIRS = {"windows", "windows.old", "program files", "program files (x86)", "programdata", "windowsapps", "wpsystem", "msocache", "recovery", "system volume information", "$recycle.bin", "perflogs"}
def is_cloud(info):
    return (getattr(info, "st_reparse_tag", 0) & 0xffff0fff) == 0x9000001a

def visible_entries(roots):
    # Windows supplies the file attributes with the directory listing.
    cloud_roots = [os.path.normcase(os.path.abspath(v)) for k,v in os.environ.items() if k.lower().startswith("onedrive") and v]
    stack = list(roots)
    while stack:
        base = stack.pop()
        if any(part.lower() in SYSTEM_DIRS for part in Path(base).parts):
            continue
        folded = os.path.normcase(os.path.abspath(base))
        synced = any(folded == d or folded.startswith(d + os.sep) for d in cloud_roots) or any(part.lower().startswith("onedrive") for part in Path(base).parts)
        try:
            with os.scandir(base) as entries:
                for item in entries:
                    name = item.name
                    if name.lower() in SYSTEM_DIRS or name.lower() in SKIP or name.startswith((".", "$")):
                        continue
                    try:
                        info = item.stat(follow_symlinks=False)
                        attrs = info.st_file_attributes
                        cloud = is_cloud(info)
                        if attrs & (stat.FILE_ATTRIBUTE_SYSTEM | stat.FILE_ATTRIBUTE_HIDDEN) or (attrs & stat.FILE_ATTRIBUTE_REPARSE_POINT and not cloud):
                            continue
                        folder = bool(attrs & stat.FILE_ATTRIBUTE_DIRECTORY)
                        yield item.path, name, info, folder, synced or cloud or bool(attrs & CLOUD_RECALL)
                        if folder and not attrs & CLOUD_RECALL:
                            stack.append(item.path)
                    except OSError:
                        continue
        except OSError:
            continue

def rebuild(db, req):
    roots = req.get("roots") or [req["root"]]
    db.execute("create virtual table if not exists items using fts5(path UNINDEXED,name,body,ext UNINDEXED,mtime UNINDEXED, tokenize='unicode61')")
    db.execute("create table if not exists stamps(path text primary key, stamp text, seen integer)")
    if "entry" not in {r[1] for r in db.execute("pragma table_info(stamps)")}:
        db.execute("alter table stamps add column entry integer")
        db.execute("update stamps set entry=(select rowid from items where path=stamps.path limit 1)")
    generation = time.time_ns()
    for count,(path,name,info,folder,names_only) in enumerate(visible_entries(roots)):
        ext = "folder" if folder else Path(name).suffix.lower()
        stamp = f"{info.st_mtime_ns}/{info.st_size}/{int(names_only)}"
        row = db.execute("select stamp,entry from stamps where path=?", (path,)).fetchone()
        if not row or row[0] != stamp:
            if row:
                db.execute("delete from items where rowid=?", (row[1],))
            body = excerpt(path, ext) if req["contents"] and not names_only and ext != "folder" else ""
            entry = db.execute("insert into items values(?,?,?,?,?)", (path, name, body, ext, int(info.st_mtime))).lastrowid
            db.execute("insert or replace into stamps(path,stamp,seen,entry) values(?,?,?,?)", (path, stamp, generation, entry))
        else:
            db.execute("update stamps set seen=? where path=?", (generation, path))
        if count % 250 == 0:
            db.commit()
    db.execute("delete from items where rowid in(select entry from stamps where seen<>?)", (generation,))
    db.execute("delete from stamps where seen<>?", (generation,))
    db.commit()
    return db.execute("select count(*) from stamps").fetchone()[0]

def search(db, query, correct_typos=True):
    if not db.execute("select name from sqlite_master where name='items'").fetchone():
        return []
    query = re.sub(r"\b(?:can you|could you|i(?:'m| am) looking for|help me find|i need|do i have|i worked on|i edited|the one|related to|talks? about)\b", " ", query, flags=re.I)
    words = re.findall(r"[^\W_]+", query.casefold())[:26]
    types, terms = set(), []
    for word in words:
        group = GROUPS.get(word.rstrip("s"))
        if group:
            types.update(group)
        elif word not in STOP:
            terms.append(word)
    filters, args = [], []
    if types:
        filters.append("ext in (" + ",".join("?" for _ in types) + ")")
        args.extend(sorted(types))
    today = dt.datetime.combine(dt.date.today(), dt.time())
    for date, start, end in [("yesterday",today-dt.timedelta(days=1),today),("today",today,None),("last week",today-dt.timedelta(days=7),None),("this week",today-dt.timedelta(days=today.weekday()),None),("last month",today-dt.timedelta(days=30),None)]:
        if date in query.casefold():
            filters.append("cast(mtime as integer)>=?")
            args.append(int(start.timestamp()))
            if end:
                filters.append("cast(mtime as integer)<?")
                args.append(int(end.timestamp()))
            break
    if terms:
        filters.append("items match ?")
        args.append(" AND ".join('"'+term+'"*' for term in dict.fromkeys(terms)))
    sql = "select path,ext," + ("snippet(items,2,'','',' … ',12)" if terms else "''") + " from items"
    if filters:
        sql += " where " + " AND ".join(filters)
    sql += " order by " + ("bm25(items,0,8,1), " if terms else "") + "cast(mtime as integer) desc limit 20"
    results = [{"path": p, "kind": e, "excerpt": " ".join(s.split())[:145]} for p, e, s in db.execute(sql, args)]
    if results or not correct_typos or not terms or len(terms) > 5:
        return results
    db.execute("create virtual table if not exists temp.name_terms using fts5vocab(main, items, col)")
    corrected = query
    for term in terms:
        if len(term) < 5:
            continue
        prefix = term[0]
        candidates = [row[0] for row in db.execute(
            "select term from name_terms where col='name' and term>=? and term<? and length(term) between ? and ? limit 1200",
            (prefix, chr(ord(prefix) + 1), len(term) - 1, len(term) + 1),
        )]
        if any(word.startswith(term) for word in candidates):
            continue
        nearest = difflib.get_close_matches(term, candidates, n=1, cutoff=.78)
        if nearest:
            corrected = re.sub(r"\b"+re.escape(term)+r"\b", lambda _: nearest[0], corrected, flags=re.I)
    return search(db, corrected, False) if corrected != query else results

def main():
    req = json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))
    with sqlite3.connect(req["db"], timeout=10) as db:
        db.execute("pragma journal_mode=WAL")
        result = rebuild(db,req) if req["action"]=="index" else search(db,req["query"])
    print(json.dumps({"result":result}))
if __name__ == "__main__":
    main()
