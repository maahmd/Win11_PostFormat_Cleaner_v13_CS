#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
فاحص أسبوعي مزدوج المصدر لتطبيقات Windows 11 الجديدة:
1. Raphire/Win11Debloat (Config/Apps.json + Config/Languages/en-US/Apps.json)
2. memstechtips/Winhance (WindowsAppDefinitions.cs)

المزايا:
- مقارنة غير حساسة لحالة الأحرف ودعم البادئات النجمية (مثل WindowsWorkload.*) وإزالة لاحقة الناشر (_8wekyb3d8bbwe).
- استبعاد تلقائي للتطبيقات الموقوفة أو القديمة أو الملغاة (discontinued / deprecated / legacy).
- استبعاد أدوات مصنّعي اللابتوبات (OEM) والتطبيقات الإعلانية الخارجية التي يصنّفها AppxScannerService تلقائياً.
- فصل التطبيقات العادية عن مكوّنات النظام الحساسة أو غير القابلة لإعادة التثبيت (Edge / OneDrive / Recall / Copilot / Non-Reinstallable).
"""

from __future__ import annotations
import json
import os
import re
import sys
import urllib.request
from pathlib import Path

ROOT_DIR = Path(__file__).resolve().parent.parent
LOCAL_DB_PATH = ROOT_DIR / "Data" / "apps_db.json"
REPORT_PATH = ROOT_DIR / "missing_report.md"

DEBLOAT_APPS_URL = "https://raw.githubusercontent.com/Raphire/Win11Debloat/master/Config/Apps.json"
DEBLOAT_LANG_URL = "https://raw.githubusercontent.com/Raphire/Win11Debloat/master/Config/Languages/en-US/Apps.json"
WINHANCE_DEFS_URL = "https://raw.githubusercontent.com/memstechtips/Winhance/main/src/Winhance.Core/Features/SoftwareApps/Catalogs/WindowsAppDefinitions.cs"

# قائمة حظر صريحة للتطبيقات الميتة أو الموقوفة رسمياً من Microsoft حتى لا تُرسل في تقارير أسبوعية
KNOWN_DISCONTINUED_PACKAGES = {
    "microsoft.bingfoodanddrink",
    "microsoft.binghealthandfitness",
    "microsoft.bingtranslator",
    "microsoft.bingtravel",
    "microsoft.microsoftpowerbiforwindows",
    "microsoft.print3d",
    "microsoft.mspaint",          # Paint 3D (موقوف رسمياً في نوفمبر 2024)
    "microsoft.paint3d",
    "microsoft.remotedesktop",    # استُبدل بـ Windows App (MicrosoftCorporationII.Windows365)
    "microsoft.3dbuilder",
    "microsoft.messaging",
    "microsoft.oneconnect",
    "microsoft.people",
    "microsoft.skypeapp",
    "microsoft.wallet",
    "microsoft.windowsmaps",
    "microsoft.windowscommunicationsapps",
    "microsoft.mixedreality.portal",
    "microsoft.microsoft3dviewer",
    "microsoft.549981c3f5f10",    # Cortana
    "microsoft.xboxapp",          # Xbox Console Companion القديم
}

DISCONTINUED_KEYWORDS_RE = re.compile(
    r"\b(discontinued|deprecated|legacy|obsolete|retired|no longer supported|no longer available)\b",
    re.IGNORECASE,
)

# حزم المصنّعين والترويج الخارجي المصنّفة تلقائياً عبر Regex داخل AppxScannerService.cs
AUTO_CLASSIFIED_OEM_OR_PROMO_RE = re.compile(
    r"^(AD2F1837\.|E046963F\.|E0469640\.|B9ECED6F\.|SAMSUNGELECTRONICS|9426MICRO-STAR|"
    r"DellInc\.|AcerIncorporated\.|LenovoCompanyLimited\.|LGElectronics\.|"
    r"SpotifyAB\.|Netflix\.|Disney\.|BytedancePte\.|Facebook\.|Instagram\.|"
    r"AmazonVideo\.|king\.com\.|LinkedInforWindows|AdobeSystemsIncorporated\.)",
    re.IGNORECASE,
)

SENSITIVE_KEYWORDS_RE = re.compile(
    r"(edge|onedrive|recall|copilot|webview|store|sechealth|aix|workload)",
    re.IGNORECASE,
)


def fetch_text(url: str) -> str:
    req = urllib.request.Request(
        url,
        headers={"User-Agent": "Win11Cleaner-UpstreamSync/13.4 (+https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS)"},
    )
    with urllib.request.urlopen(req, timeout=20) as resp:
        return resp.read().decode("utf-8-sig")


def normalize_pkg_id(raw_id: str) -> str:
    cleaned = raw_id.strip().strip("*")
    # إزالة لاحقة معرّف ناشر المتجر إن وُجدت مثل _8wekyb3d8bbwe
    cleaned = re.sub(r"_[a-z0-9]{13}$", "", cleaned, flags=re.IGNORECASE)
    return cleaned


def load_local_db(path: Path) -> tuple[set[str], list[str]]:
    with path.open("r", encoding="utf-8") as f:
        data = json.load(f)
    apps = data.get("apps", {})
    exact = set()
    prefixes = []
    for key in apps.keys():
        k_low = key.strip().lower()
        if k_low.endswith("*"):
            prefixes.append(k_low[:-1])
        else:
            exact.add(normalize_pkg_id(key).lower())
    return exact, prefixes


def is_in_local_db(pkg_id: str, exact_ids: set[str], prefixes: list[str]) -> bool:
    low = pkg_id.lower()
    if low in exact_ids:
        return True
    return any(low.startswith(pref) for pref in prefixes)


def is_discontinued(pkg_id: str, friendly: str, desc: str) -> bool:
    if pkg_id.lower() in KNOWN_DISCONTINUED_PACKAGES:
        return True
    combined = f"{friendly} {desc}"
    return bool(DISCONTINUED_KEYWORDS_RE.search(combined))


def collect_win11debloat() -> dict[str, dict]:
    found: dict[str, dict] = {}
    apps_json = json.loads(fetch_text(DEBLOAT_APPS_URL))
    lang_json = json.loads(fetch_text(DEBLOAT_LANG_URL))
    en_map = lang_json.get("Apps", lang_json) if isinstance(lang_json, dict) else {}

    for entry in apps_json.get("Apps", []):
        raw_app_id = entry.get("AppId", "")
        app_ids = raw_app_id if isinstance(raw_app_id, list) else [raw_app_id]
        rec = str(entry.get("Recommendation", "optional")).strip().lower()

        for raw_id in app_ids:
            if not raw_id or not isinstance(raw_id, str):
                continue
            pkg_id = normalize_pkg_id(raw_id)
            if not pkg_id:
                continue

            # التركيز على حزم ويندوز ومايكروسوفت الرسمية وتجاوز إعلانات الطرف الثالث وأدوات المصنّعين
            if AUTO_CLASSIFIED_OEM_OR_PROMO_RE.search(pkg_id):
                continue
            if not (
                pkg_id.lower().startswith(("microsoft", "windows", "clipchamp", "msteams", "aimgr"))
            ):
                continue

            info = en_map.get(raw_id, en_map.get(pkg_id, {})) if isinstance(en_map, dict) else {}
            friendly = str(info.get("FriendlyName") or pkg_id).strip()
            desc = str(info.get("Description") or "").strip()

            found[pkg_id.lower()] = {
                "id": pkg_id,
                "friendly": friendly,
                "description": desc,
                "sources": {"Win11Debloat"},
                "recommendation": rec,
                "can_reinstall": True,
                "sensitive": rec in ("unsafe", "danger") or bool(SENSITIVE_KEYWORDS_RE.search(pkg_id)),
            }
    return found


def collect_winhance() -> dict[str, dict]:
    found: dict[str, dict] = {}
    cs_text = fetch_text(WINHANCE_DEFS_URL)
    blocks = re.split(r"\bnew\(\)\s*\{", cs_text)[1:]

    for block in blocks:
        name_m = re.search(r'\bName\s*=\s*"([^"]+)"', block)
        desc_m = re.search(r'\bDescription\s*=\s*"([^"]+)"', block)
        grp_m = re.search(r'\bGroupName\s*=\s*"([^"]+)"', block)
        reinstall_m = re.search(r"\bCanBeReinstalled\s*=\s*(true|false)", block, re.IGNORECASE)
        pkgs_m = re.search(r"\bAppxPackageName\s*=\s*\[([^\]]+)\]", block, re.DOTALL)

        if not pkgs_m:
            continue

        friendly = name_m.group(1).strip() if name_m else ""
        desc = desc_m.group(1).strip() if desc_m else ""
        group = grp_m.group(1).strip() if grp_m else ""
        can_reinstall = True if not reinstall_m else (reinstall_m.group(1).lower() == "true")

        for raw_pkg in re.findall(r'"([^"]+)"', pkgs_m.group(1)):
            pkg_id = normalize_pkg_id(raw_pkg)
            if not pkg_id or AUTO_CLASSIFIED_OEM_OR_PROMO_RE.search(pkg_id):
                continue

            is_sens = (not can_reinstall) or group.lower() == "system" or bool(SENSITIVE_KEYWORDS_RE.search(pkg_id))
            found[pkg_id.lower()] = {
                "id": pkg_id,
                "friendly": friendly or pkg_id,
                "description": desc,
                "sources": {"Winhance"},
                "recommendation": "caution (non-reinstallable)" if not can_reinstall else f"winhance:{group or 'app'}",
                "can_reinstall": can_reinstall,
                "sensitive": is_sens,
            }
    return found


def main() -> int:
    exact_local, prefix_local = load_local_db(LOCAL_DB_PATH)

    merged: dict[str, dict] = {}
    errors: list[str] = []

    try:
        debloat_items = collect_win11debloat()
        for k, v in debloat_items.items():
            merged[k] = v
    except Exception as exc:
        errors.append(f"Win11Debloat fetch error: {exc}")

    try:
        winhance_items = collect_winhance()
        for k, v in winhance_items.items():
            if k in merged:
                merged[k]["sources"].add("Winhance")
                if not merged[k]["description"] and v["description"]:
                    merged[k]["description"] = v["description"]
                if not v["can_reinstall"]:
                    merged[k]["can_reinstall"] = False
                    merged[k]["sensitive"] = True
            else:
                merged[k] = v
    except Exception as exc:
        errors.append(f"Winhance fetch error: {exc}")

    if not merged and errors:
        print("\n".join(errors), file=sys.stderr)
        return 1

    skipped_discontinued = 0
    normal_missing: list[dict] = []
    sensitive_missing: list[dict] = []

    for key in sorted(merged.keys()):
        item = merged[key]
        pkg_id = item["id"]

        if is_in_local_db(pkg_id, exact_local, prefix_local):
            continue

        if is_discontinued(pkg_id, item["friendly"], item["description"]):
            skipped_discontinued += 1
            continue

        if item["sensitive"]:
            sensitive_missing.append(item)
        else:
            normal_missing.append(item)

    total_new = len(normal_missing) + len(sensitive_missing)

    print(
        f"Checked upstream packages: {len(merged)} | "
        f"Local DB entries: {len(exact_local)} (+{len(prefix_local)} wildcard) | "
        f"Filtered discontinued/legacy: {skipped_discontinued} | "
        f"New normal: {len(normal_missing)} | New sensitive: {len(sensitive_missing)}"
    )

    lines: list[str] = ["<!-- upstream-apps-sync -->"]
    lines.append(
        "تم رصد حزم تطبيقات جديدة نشطة في مصدري المراقبة (**`Raphire/Win11Debloat`** + **`memstechtips/Winhance`**) "
        "غير مضافة بعد إلى `Data/apps_db.json` (بعد استبعاد التطبيقات الموقوفة والقديمة تلقائياً):\n"
    )

    if normal_missing:
        lines.append(f"### 1. تطبيقات عادية مقترحة للمراجعة ({len(normal_missing)})")
        for it in normal_missing:
            srcs = " + ".join(sorted(it["sources"]))
            desc = f" — {it['description']}" if it["description"] else ""
            lines.append(f"- `{it['id']}` (**{it['friendly']}**) `[{srcs}]`{desc}")
        lines.append("")

    if sensitive_missing:
        lines.append(f"### 2. مكوّنات حساسة أو متقدمة غير قابلة لإعادة التثبيت من المتجر ({len(sensitive_missing)})")
        lines.append("> **تنبيه:** هذه الحزم تمس مكوّنات حساسة أو لا يمكن إعادة تثبيتها من المتجر، لذا إن أضفتها إلى `Data/apps_db.json` يُفضّل تصنيفها `CAUTION` أو `DANGER`.\n")
        for it in sensitive_missing:
            srcs = " + ".join(sorted(it["sources"]))
            reinst = "غير قابلة لإعادة التثبيت" if not it["can_reinstall"] else "مكوّن حساس"
            desc = f" — {it['description']}" if it["description"] else ""
            lines.append(f"- `{it['id']}` (**{it['friendly']}**) `[{srcs} | {reinst}]`{desc}")
        lines.append("")

    if errors:
        lines.append("### ملاحظات الاتصال بالمصادر")
        for err in errors:
            lines.append(f"- `{err}`")
        lines.append("")

    lines.append("---")
    lines.append(
        "**طريقة التحديث:** أضف ما يناسبك إلى `Data/apps_db.json` وحدّث رقم `db_version` فقط؛ "
        "سيقوم برنامج `Win11Cleaner.exe` بمزامنة القاعدة تلقائياً عند المستخدمين عبر الإنترنت فور فتحه دون الحاجة لبناء إصدار `.exe` جديد."
    )

    if total_new > 0:
        REPORT_PATH.write_text("\n".join(lines) + "\n", encoding="utf-8")
    elif REPORT_PATH.exists():
        REPORT_PATH.unlink()

    gh_out = os.environ.get("GITHUB_OUTPUT")
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as gh:
            gh.write(f"count={total_new}\n")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
