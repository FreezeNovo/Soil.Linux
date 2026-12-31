"""Public upstream drift report. Exit 0 unchanged, 1 changed, 2 incomplete.
No checkout, credentials from the launcher, update, or baseline writes.
"""
import hashlib
import json
import os
import re
import subprocess
from pathlib import Path

BASELINE = Path(__file__).with_name("upstream-baseline.json")
BRANCHES = {
    "ottercorp/XIVLauncher.Core": "cn",
    "ottercorp/FFXIVQuickLauncher": "xlcore",
    "AtmoOmen/FFXIVQuickLauncher": "CN",
    "LingLambda/XIVLauncherCN.Linux": "main",
}


def run(*args):
    return subprocess.run(args, capture_output=True, check=True, timeout=25,
                          env={**os.environ, "GIT_TERMINAL_PROMPT": "0"}).stdout


def get_json(url):
    data = run("curl", "-q", "-fsS", "--max-time", "20", "--max-filesize", "4194304",
               "-A", "SoilLinux/1.0", url)
    return json.loads(data)


def head(repo):
    ref = "refs/heads/" + BRANCHES[repo]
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
            or any(not name.startswith("UIRes/") or not re.fullmatch("[A-F0-9]{64}", digest)
                   for name, digest in entries)):
        raise ValueError("unexpected manifest")
    return {"version": data["Version"], "count": len(entries),
            "entries_sha256": hashlib.sha256(json.dumps(entries).encode()).hexdigest()}


def game():
    data = get_json("https://v3launcher.jijiagames.com/v3launcher/build/ver2data/100001900/8847/-1/ver2.dat")
    target, = [area["must"] for area in data["areas"] if area["id"] == "0"]
    versions = {p["versionView"] for p in data["packages"] if p["to"] == target}
    version, = versions
    if not re.fullmatch(r"[0-9.]+", target) or not re.fullmatch(r"[0-9._]+", version):
        raise ValueError("unexpected version")
    return {"data": target, "view": version}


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
                print(f"https://github.com/{name}/compare/{previous}...{current}")
    return status


if __name__ == "__main__":
    sources = {repo: lambda repo=repo: head(repo) for repo in BRANCHES}
    sources.update({"Dalamud": framework, "Assets": assets, "SDO-V3": game})
    raise SystemExit(report(sources, json.loads(BASELINE.read_text(encoding="utf-8"))))
