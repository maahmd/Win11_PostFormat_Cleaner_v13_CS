#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
رادار أسبوعي لتتبّع الميزات والإصدارات الجديدة في 7 مشاريع عالمية مرجعية لويندوز 11:
- ChrisTitusTech/winutil
- Raphire/Win11Debloat
- hellzerg/optimizer
- memstechtips/Winhance
- zoicware/RemoveWindowsAI
- farag2/Sophia-Script-for-Windows
- ShadowWhisperer/Remove-MS-Edge

يعتمد على مكتبات Python القياسية فقط، ولا يعدّل كود البرنامج تلقائياً أبداً؛
إنما ينتج تقريراً مرتباً بصيغة Markdown لتقوم بمراجعته عبر تذكرة GitHub Issue.
"""

from __future__ import annotations

import argparse
import datetime as dt
import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any

ROOT_DIR = Path(__file__).resolve().parent.parent
DEFAULT_WATCHLIST = ROOT_DIR / "Tools" / "upstream_watchlist.json"
DEFAULT_REPORT = ROOT_DIR / "upstream_features_report.md"

GITHUB_API_BASE = "https://api.github.com"
USER_AGENT = "Win11Cleaner-FeaturesRadar/13.4"
MARKER = "<!-- upstream-features-radar -->"

NON_CODE_EXTENSIONS = {
    ".md", ".txt", ".rst", ".png", ".jpg", ".jpeg", ".gif",
    ".svg", ".webp", ".ico", ".license",
}
IGNORED_PREFIXES = (
    ".github/", "docs/", "img/", "images/", "assets/",
)


def api_get_json(path: str) -> Any:
    url = path if path.startswith("http") else f"{GITHUB_API_BASE}{path}"
    headers = {
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": USER_AGENT,
    }
    token = os.environ.get("GITHUB_TOKEN", "").strip()
    if token:
        headers["Authorization"] = f"Bearer {token}"

    req = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(req, timeout=25) as resp:
        return json.loads(resp.read().decode("utf-8"))


def is_code_file(filename: str) -> bool:
    low = filename.strip().lower().replace("\\", "/")
    if any(low.startswith(pref) for pref in IGNORED_PREFIXES):
        return False
    ext = Path(low).suffix
    if ext in NON_CODE_EXTENSIONS:
        return False
    base = Path(low).name
    if base in {"license", "license.txt", "readme", "changelog", "contributing"}:
        return False
    return True


def clean_body(raw: str, max_lines: int = 16, max_chars: int = 1200) -> str:
    if not raw:
        return ""
    text = raw.replace("\r\n", "\n").replace("\r", "\n")
    # Remove HTML comments and tags
    text = re.sub(r"<!--.*?-->", "", text, flags=re.DOTALL)
    text = re.sub(r"<[^>]+>", "", text)
    # Remove markdown images and linked badges
    text = re.sub(r"\[!\[[^\]]*\]\([^)]*\)\]\([^)]*\)", "", text)
    text = re.sub(r"!\[[^\]]*\]\([^)]*\)", "", text)

    lines: list[str] = []
    for line in text.split("\n"):
        s = line.strip()
        if not s:
            continue
        if s.startswith("---") or s.startswith("***"):
            continue
        # Skip raw checksum/download boilerplate
        if re.search(r"sha-?256|full changelog:", s, re.IGNORECASE) and "http" in s:
            continue
        lines.append(s)
        if len(lines) >= max_lines:
            break

    out = "\n".join(lines).strip()
    if len(out) > max_chars:
        out = out[: max_chars - 3].rstrip() + "..."
    return out


def fetch_stable_releases(repo: str, per_page: int = 8) -> list[dict[str, Any]]:
    data = api_get_json(f"/repos/{repo}/releases?per_page={per_page}")
    if not isinstance(data, list):
        return []
    return [r for r in data if not r.get("draft") and not r.get("prerelease")]


def fetch_head_commit(repo: str, branch: str) -> tuple[str, str]:
    enc_branch = urllib.parse.quote(branch, safe="")
    commit = api_get_json(f"/repos/{repo}/commits/{enc_branch}")
    sha = str(commit.get("sha", ""))
    cdate = str(
        commit.get("commit", {}).get("committer", {}).get("date")
        or commit.get("commit", {}).get("author", {}).get("date")
        or ""
    )[:10]
    return sha, cdate


def update_baseline(watchlist_path: Path) -> int:
    data = json.loads(watchlist_path.read_text(encoding="utf-8"))
    sources = data.get("sources", [])
    errors = 0

    for src in sources:
        repo = src["repo"]
        branch = src.get("default_branch", "main")
        try:
            # Verify repo default branch dynamically just in case
            repo_info = api_get_json(f"/repos/{repo}")
            branch = repo_info.get("default_branch") or branch
            src["default_branch"] = branch

            sha, cdate = fetch_head_commit(repo, branch)
            src["last_reviewed_sha"] = sha

            releases = fetch_stable_releases(repo, per_page=5)
            if releases:
                latest_rel = releases[0]
                src["last_reviewed_tag"] = str(latest_rel.get("tag_name", ""))
                rel_date = str(latest_rel.get("published_at") or "")[:10]
                src["last_reviewed_date"] = rel_date if src.get("track_mode") == "release" else (cdate or rel_date)
            else:
                src["last_reviewed_tag"] = ""
                src["last_reviewed_date"] = cdate

            print(
                f"[BASELINE] {repo} | branch={branch} | "
                f"tag={src['last_reviewed_tag'] or '-'} | "
                f"sha={sha[:12]} | date={src['last_reviewed_date']}"
            )
        except Exception as exc:
            errors += 1
            print(f"[WARN] Failed to update baseline for {repo}: {exc}", file=sys.stderr)

    data["updated_at"] = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d")
    watchlist_path.write_text(
        json.dumps(data, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )

    if errors and errors == len(sources):
        return 1
    return 0


def check_releases(src: dict[str, Any]) -> dict[str, Any] | None:
    repo = src["repo"]
    last_tag = str(src.get("last_reviewed_tag", "")).strip()
    releases = fetch_stable_releases(repo, per_page=8)
    if not releases:
        return None

    new_releases: list[dict[str, Any]] = []
    for rel in releases:
        tag = str(rel.get("tag_name", "")).strip()
        if not tag:
            continue
        if last_tag and tag == last_tag:
            break
        new_releases.append(rel)
        if len(new_releases) >= 5:
            break

    if not new_releases:
        return None

    newest = new_releases[0]
    new_tag = str(newest.get("tag_name", "")).strip()
    pub_date = str(newest.get("published_at") or "")[:10]
    url = str(newest.get("html_url") or f"https://github.com/{repo}/releases")

    sections: list[str] = []
    for rel in new_releases[:3]:
        rtag = str(rel.get("tag_name", "")).strip()
        rdate = str(rel.get("published_at") or "")[:10]
        rurl = str(rel.get("html_url") or url)
        rbody = clean_body(str(rel.get("body") or ""))
        header = f"- **[{rtag}]({rurl})** ({rdate})"
        if rbody:
            quoted = "\n".join(f"  > {ln}" for ln in rbody.split("\n"))
            sections.append(f"{header}\n{quoted}")
        else:
            sections.append(header)

    if len(new_releases) > 3:
        sections.append(f"- *... وعدد `{len(new_releases) - 3}` إصدارات إضافية أحدث من `{last_tag}`.*")

    return {
        "kind": "release",
        "repo": repo,
        "name": src.get("name", repo),
        "focus_ar": src.get("focus_ar", ""),
        "previous": last_tag or "—",
        "current": f"`{new_tag}` ({pub_date})" if pub_date else f"`{new_tag}`",
        "url": url,
        "details_md": "\n".join(sections),
    }


def check_commits(src: dict[str, Any]) -> dict[str, Any] | None:
    repo = src["repo"]
    branch = str(src.get("default_branch", "main")).strip() or "main"
    last_sha = str(src.get("last_reviewed_sha", "")).strip()
    last_date = str(src.get("last_reviewed_date", "")).strip()

    commits: list[dict[str, Any]] = []
    code_files: list[str] = []
    compare_url = f"https://github.com/{repo}/commits/{branch}"
    used_compare_files = False

    if last_sha:
        enc_ref = urllib.parse.quote(f"{last_sha}...{branch}", safe=".")
        try:
            cmp_data = api_get_json(f"/repos/{repo}/compare/{enc_ref}")
            ahead_by = int(cmp_data.get("ahead_by", 0))
            if ahead_by == 0:
                return None
            raw_files = cmp_data.get("files")
            if isinstance(raw_files, list):
                used_compare_files = True
                code_files = [
                    str(f.get("filename", ""))
                    for f in raw_files
                    if f.get("filename") and is_code_file(str(f.get("filename", "")))
                ]
                if not code_files:
                    return None
            raw_commits = cmp_data.get("commits")
            if isinstance(raw_commits, list):
                commits = list(reversed(raw_commits))
            compare_url = str(cmp_data.get("html_url") or compare_url)
        except urllib.error.HTTPError as exc:
            if exc.code != 404:
                raise
            # Fallback if history was force-pushed/rebased
            enc_branch = urllib.parse.quote(branch, safe="")
            raw_list = api_get_json(f"/repos/{repo}/commits?sha={enc_branch}&per_page=10")
            if isinstance(raw_list, list):
                for c in raw_list:
                    sha = str(c.get("sha", ""))
                    cdate = str(
                        c.get("commit", {}).get("committer", {}).get("date")
                        or c.get("commit", {}).get("author", {}).get("date")
                        or ""
                    )[:10]
                    if last_sha and sha.startswith(last_sha[:12]):
                        break
                    if last_date and cdate and cdate <= last_date:
                        continue
                    commits.append(c)
    else:
        enc_branch = urllib.parse.quote(branch, safe="")
        raw_list = api_get_json(f"/repos/{repo}/commits?sha={enc_branch}&per_page=5")
        if isinstance(raw_list, list):
            commits = raw_list

    non_merge: list[tuple[str, str, str, str]] = []
    for c in commits:
        msg_full = str(c.get("commit", {}).get("message", "")).strip()
        msg = msg_full.split("\n", 1)[0].strip()
        if not msg or msg.lower().startswith("merge "):
            continue
        sha = str(c.get("sha", ""))
        cdate = str(
            c.get("commit", {}).get("committer", {}).get("date")
            or c.get("commit", {}).get("author", {}).get("date")
            or ""
        )[:10]
        curl = str(c.get("html_url") or f"https://github.com/{repo}/commit/{sha}")
        non_merge.append((sha, cdate, msg, curl))
        if len(non_merge) >= 10:
            break

    if not non_merge:
        return None

    # Deduplicate and limit changed code filenames
    seen_files: set[str] = set()
    shown_files: list[str] = []
    for fn in code_files:
        if fn not in seen_files:
            seen_files.add(fn)
            shown_files.append(fn)
        if len(shown_files) >= 8:
            break

    newest_sha, newest_date, _, _ = non_merge[0]
    lines = [f"- [`{sha[:10]}`]({curl}) ({cdate}): {msg}" for sha, cdate, msg, curl in non_merge]
    if used_compare_files and shown_files:
        extra = f" *(+{len(code_files) - len(shown_files)} ملفات أخرى)*" if len(code_files) > len(shown_files) else ""
        files_str = "، ".join(f"`{f}`" for f in shown_files)
        lines.append("")
        lines.append(f"**ملفات الكود المتغيّرة:** {files_str}{extra}")

    return {
        "kind": "commits",
        "repo": repo,
        "name": src.get("name", repo),
        "focus_ar": src.get("focus_ar", ""),
        "previous": f"`{last_sha[:10]}`" if last_sha else "—",
        "current": f"`{newest_sha[:10]}` ({len(non_merge)} تعديلات جديدة، {newest_date})",
        "url": compare_url,
        "details_md": "\n".join(lines),
    }


def build_report(updates: list[dict[str, Any]], total_sources: int) -> str:
    today = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d")
    lines = [
        MARKER,
        f"## 🛰️ رادار الميزات والإصدارات الجديدة ({total_sources} مصادر عالمية)",
        "",
        f"> تاريخ الفحص: `{today}` — تم رصد تحديثات في **{len(updates)}** من أصل **{total_sources}** مشاريع مرجعية.",
        "> **ملاحظة أمان:** لا يقوم البوت بتعديل كود البرنامج تلقائياً؛ هذا التقرير مخصّص للمراجعة اليدوية واختيار الميزات المفيدة فقط.",
        "",
        "| المشروع | التخصص | آخر مراجعة | التحديث الجديد | الرابط |",
        "|---|---|---|---|---|",
    ]

    for u in updates:
        lines.append(
            f"| **{u['name']}**<br>`{u['repo']}` | {u['focus_ar']} | {u['previous']} | {u['current']} | [مراجعة]({u['url']}) |"
        )

    lines.append("")
    lines.append("---")
    lines.append("")

    for u in updates:
        kind_label = "إصدار جديد (Release)" if u["kind"] == "release" else "تعديلات برمجية جديدة (Commits)"
        lines.append(f"### {u['name']} (`{u['repo']}`) — {kind_label}")
        lines.append("")
        lines.append(u["details_md"])
        lines.append("")

    lines.append("---")
    lines.append("بعد مراجعة التحديثات وإضافة ما يناسبك، حدّث نقطة الأساس بالأمر:")
    lines.append("```bash")
    lines.append("python3 Tools/check_upstream_features.py --update-baseline")
    lines.append("```")
    lines.append("")
    return "\n".join(lines)


def write_github_output(count: int) -> None:
    gh_out = os.environ.get("GITHUB_OUTPUT", "").strip()
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as f:
            f.write(f"count={count}\n")


def main() -> int:
    parser = argparse.ArgumentParser(description="Check 7 upstream Windows 11 repos for new releases/features.")
    parser.add_argument("--watchlist", type=Path, default=DEFAULT_WATCHLIST)
    parser.add_argument("--report", type=Path, default=DEFAULT_REPORT)
    parser.add_argument("--update-baseline", action="store_true")
    args = parser.parse_args()

    if args.update_baseline:
        return update_baseline(args.watchlist)

    data = json.loads(args.watchlist.read_text(encoding="utf-8"))
    sources = data.get("sources", [])

    updates: list[dict[str, Any]] = []
    errors = 0

    for src in sources:
        repo = src["repo"]
        mode = str(src.get("track_mode", "release")).strip().lower()
        try:
            hit: dict[str, Any] | None = None
            if mode == "release":
                hit = check_releases(src)
            elif mode == "commits":
                hit = check_commits(src)
            elif mode == "release_or_commits":
                hit = check_releases(src)
                if hit is None:
                    hit = check_commits(src)
            else:
                print(f"[WARN] Unknown track_mode '{mode}' for {repo}, defaulting to release.", file=sys.stderr)
                hit = check_releases(src)

            if hit is not None:
                updates.append(hit)
        except Exception as exc:
            errors += 1
            print(f"[WARN] Error checking {repo}: {exc}", file=sys.stderr)

    if updates:
        args.report.write_text(build_report(updates, len(sources)), encoding="utf-8")
    elif args.report.exists():
        args.report.unlink()

    write_github_output(len(updates))
    print(f"Checked upstream repos: {len(sources)} | With updates: {len(updates)} | Errors: {errors}")

    if sources and errors == len(sources):
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
