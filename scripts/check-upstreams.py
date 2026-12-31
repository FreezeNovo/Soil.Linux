"""Public upstream drift report. Exit 0 unchanged, 1 changed, 2 incomplete.
No checkout, credentials from the launcher, update, or baseline writes.
"""
import hashlib
import json
import os
import re
import sys
import subprocess
from pathlib import Path

BASELINE = Path(__file__).with_name("upstream-baseline.json")
BRANCHES = {
    "ottercorp/XIVLauncher.Core": "cn",
    "ottercorp/FFXIVQuickLauncher": "xlcore",
    "AtmoOmen/FFXIVQuickLauncher": "CN",
    "LingLambda/XIVLauncherCN.Linux": "main",
    "ottercorp/FFXIVQuickLauncher@CN": "CN",
    "goatcorp/XIVLauncher.Core": "main",
    "goatcorp/FFXIVQuickLauncher": "master",
    "goatcorp/xlcore-distrib": "main",
    "Dalamud-DailyRoutines/DalamudAssets": "master",
}


def run(*args):
    return subprocess.run(args, capture_output=True, check=True, timeout=55,
                          env={**{k:v for k,v in os.environ.items() if k not in ("GH_TOKEN", "GITHUB_TOKEN")},
                              "GIT_TERMINAL_PROMPT": "0"}).stdout


def get_json(url):
    # The read-only workflow token is restricted to GitHub API calls, never download hosts.
    if url.startswith("https://api.github.com/") and os.environ.get("GH_TOKEN"):
        return json.loads(subprocess.run(["gh", "api", "--hostname", "github.com", url.removeprefix("https://api.github.com/")],
                                         capture_output=True, timeout=35, check=True).stdout)
    data = run("curl", "-q", "-fsS", "--max-time", "50", "--max-filesize", "8388608",
               "-A", "SoilLinux/1.0", url)
    return json.loads(data)


def head(repo):
    ref = "refs/heads/" + BRANCHES[repo]
    repo = repo.split("@")[0]
    if os.environ.get("GH_TOKEN"):
        obj = get_json(f"https://api.github.com/repos/{repo}/git/ref/{ref.removeprefix('refs/')}")
        sha, name = obj["object"]["sha"], obj["ref"]
    else:
        sha, name = run("git", "-c", "credential.helper=", "ls-remote", "--exit-code",
                    f"https://github.com/{repo}.git", ref).decode().split()
    if name != ref or not re.fullmatch("[a-f0-9]{40}", sha):
        raise ValueError("unexpected ref")
    return sha


def framework():
    repo = "Dalamud-DailyRoutines/Dalamud"
    release = get_json(f"https://api.github.com/repos/{repo}/releases/latest")
    tag = release["tag_name"]
    if (release["draft"] is not False or release["prerelease"] is not False
            or not re.fullmatch(r"[0-9]{2}(?:-[0-9]{2}){3}", tag)):
        raise ValueError("unexpected release")
    result = {"tag": tag}
    for name in ("latest.7z", "hashes.json"):
        asset, = [a for a in release["assets"] if a["name"] == name]
        if (asset["browser_download_url"] != f"https://github.com/{repo}/releases/download/{tag}/{name}"
                or not re.fullmatch("sha256:[a-fA-F0-9]{64}", asset["digest"])):
            raise ValueError("unexpected release metadata")
        result[name] = asset["digest"]
    return result


def assets():
    data = get_json("https://dalamud-dis.atmoomen.top/assets/manifest.json")
    entries = sorted((a["FileName"], a["Hash"]) for a in data["Assets"])
    if (type(data["Version"]) is not int or data["Version"] < 1 or not entries
            or len({name.casefold() for name, _ in entries}) != len(entries)
            or any(not name.startswith("UIRes/") or "\\" in name or any(p in ("", ".", "..") for p in name.split("/"))
                   or not re.fullmatch("[A-F0-9]{64}", digest)
                   for name, digest in entries)):
        raise ValueError("unexpected manifest")
    return {"version": data["Version"], "count": len(entries),
            "entries_sha256": hashlib.sha256(json.dumps(entries).encode()).hexdigest()}


def game():
    data = get_json("https://v3launcher.jijiagames.com/v3launcher/build/ver2data/100001900/8847/-1/ver2.dat")
    target, = [area["must"] for area in data["areas"] if area["id"] == "0"]
    versions = {p["versionView"] for p in data["packages"] if p["to"] == target}
    version, = versions
    if not re.fullmatch(r"[0-9.]{1,64}", target) or not re.fullmatch(r"[0-9._]{1,80}", version):
        raise ValueError("unexpected version")
    return {"data": target, "view": version}


def runtime():
    # Match the currently supported framework family. A new major needs a review.
    data = get_json("https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json")
    version = data["latest-runtime"]
    if not re.fullmatch(r"10\.0\.[0-9]{1,6}", version):
        raise ValueError("unexpected runtime")
    row = next((r for r in data["releases"] if r.get("runtime", {}).get("version") == version
                and r.get("windowsdesktop", {}).get("version") == version), None)
    if not row:
        raise ValueError("no paired Windows release")
    result = {"version": version}
    for key, prefix in (("runtime", "dotnet"), ("windowsdesktop", "windowsdesktop")):
        name = prefix + "-runtime-win-x64.zip"
        item, = [f for f in row[key]["files"] if f["rid"] == "win-x64" and f["name"] == name]
        if not re.fullmatch("[a-fA-F0-9]{128}", item["hash"]) or not item["url"].startswith(
                ("https://builds.dotnet.microsoft.com/", "https://download.visualstudio.microsoft.com/")):
            raise ValueError("unexpected runtime asset")
        result[key] = item["hash"].lower()
    return result


def plugins():
    data = get_json("https://raw.githubusercontent.com/Dalamud-DailyRoutines/PluginDistD17/main/pluginmaster.json")
    if not isinstance(data, list) or not data:
        raise ValueError("empty plugin index")
    for entry in data:
        if (not all(isinstance(entry[k], str) and entry[k].strip() for k in ("InternalName", "AssemblyVersion"))
                or not entry["DownloadLinkInstall"].startswith("https://")
                or type(entry["DalamudApiLevel"]) is not int):
            raise ValueError("unexpected plugin entry")
    return {"count": len(data), "api": max(i["DalamudApiLevel"] for i in data),
            "sha256": hashlib.sha256(json.dumps(data, sort_keys=True).encode()).hexdigest()}


def wine():
    data = get_json("https://api.github.com/repos/goatcorp/wine-xiv-git/releases/latest")
    tag = data["tag_name"]
    if data["draft"] or data["prerelease"] or not re.fullmatch(r"[A-Za-z0-9][a-zA-Z0-9.-]{0,63}", tag):
        raise ValueError("unexpected Wine release")
    name = f"wine-xiv-staging-fsync-git-arch-{tag}.tar.xz"
    item, = [a for a in data["assets"] if a["name"] == name]
    if not re.fullmatch("sha256:[a-f0-9]{64}", item["digest"]):
        raise ValueError("missing Wine digest")
    return {"tag": tag, "digest": item["digest"]}


def sources():
    checks = {key: lambda key=key: head(key) for key in BRANCHES}
    checks.update({"Dalamud": framework, "Assets": assets, "SDO-V3": game,
                   "Runtime": runtime, "Plugins": plugins, "Wine": wine})
    return checks


def report(checks, baseline):
    status = 0
    for name, check in checks.items():
        try:
            previous = baseline[name]
            current = check()
        except (OSError, subprocess.SubprocessError, KeyError, ValueError, TypeError, AttributeError) as exc:
            print(f"[未完成] {name} ({type(exc).__name__})")
            status = 2
            continue
        if current == previous:
            print(f"[一致] {name}")
        else:
            status = max(status, 1)
            print(f"[变化] {name} {json.dumps(previous)} -> {json.dumps(current)}")
            if name in BRANCHES:
                print(f"https://github.com/{name.split('@')[0]}/compare/{previous}...{current}")
    return status


if __name__ == "__main__":
    baseline = json.loads(BASELINE.read_text(encoding="utf-8"))
    if sys.argv[1:] == ["--actions"]:
        from maintenance import scan
        scan(sources(), baseline, BRANCHES, get_json)
    elif len(sys.argv) == 1:
        raise SystemExit(report(sources(), baseline))
    else:
        raise SystemExit("Usage: check-upstreams.py [--actions]")
