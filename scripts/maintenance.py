"""Actions-only controller. Only publish() can write to GitHub."""
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
from datetime import date, datetime, timezone
from pathlib import Path

REPO = "FreezeNovo/Soil.Linux"
ISSUES = f"repos/{REPO}/issues"
TITLE = "自动维护｜上游兼容性状态"
MARK = "<!-- soil-monitor-v1 "
BUNDLE = ("Dalamud", "Assets", "Runtime")
BASELINE = Path(__file__).with_name("upstream-baseline.json")
ERRORS = (OSError, subprocess.SubprocessError, KeyError, ValueError, TypeError, AttributeError)


def compact(obj):
    return json.dumps(obj, sort_keys=True, separators=(",", ":"))


def digest(obj):
    return hashlib.sha256(compact(obj).encode()).hexdigest()


def api(path, method="GET", **data):
    args = ["gh", "api", "--hostname", "github.com", path]
    if method == "GET":
        args.extend(["--paginate", "--slurp"])
    else:
        args.extend(["-X", method, "--input", "-"])
    return json.loads(subprocess.run(args, input=compact(data) if data else None, text=True,
                                     stdout=subprocess.PIPE, check=True, timeout=60).stdout)


def dashboard():
    pages = api(ISSUES + "?state=all&creator=github-actions%5Bbot%5D&per_page=100")
    return next((i for page in pages for i in page if i["user"]["login"] == "github-actions[bot]"
                 and i["user"]["type"] == "Bot" and "pull_request" not in i
                 and (i["body"] or "").startswith(MARK)), None)


def read_state(issue):
    if not issue:
        return {}
    state = json.loads(issue["body"].splitlines()[0].removeprefix(MARK).removesuffix(" -->"))
    if not re.fullmatch("[0-9a-f]{64}|", state["verified"]):
        raise ValueError("Invalid monitor state")
    if state["date"]:
        date.fromisoformat(state["date"])
    return state


def plan(values, previous, today, commit, manual):
    key = digest([commit, *(values[k] for k in BUNDLE)]) if all(k in values for k in BUNDLE) else ""
    when = date.fromisoformat(previous.get("date") or "1970-01-01")
    verify = bool(key) and (manual or key != previous.get("verified") or (today - when).days >= 7)
    return key, verify


def impact(name, old, new, fetch):
    repo = name.split("@")[0]
    try:
        diff = fetch(f"https://api.github.com/repos/{repo}/compare/{old}...{new}?per_page=1")
        paths = [file["filename"].lower() for file in diff["files"]]
        labels = {"登录": ("login", "auth", "sdo"), "游戏启动": ("game", "launchservice"),
                  "更新": ("patch", "update", "distrib"), "框架": ("dalamud", "inject"),
                  "Linux": ("wine", "linux", "compatibility", "dxvk")}
        areas = [label for label, words in labels.items() if any(w in p for p in paths for w in words)]
        if len(paths) >= 300 or diff.get("status") != "ahead":
            areas.append("需查看完整差异")
        return "、".join(areas) or "查看差异"
    except ERRORS:
        return "差异待查"


def scan(checks, baseline, branches, fetch):
    previous = read_state(dashboard())
    values, errors, areas = {}, {}, {}
    for key, check in checks.items():
        try:
            values[key] = check()
        except ERRORS as exc:
            print(f"检查未完成 {key} ({type(exc).__name__})", flush=True)
            errors[key] = min(2, previous.get("errors", {}).get(key, 0) + 1)
            continue
        if key in branches and values[key] != baseline[key]:
            areas[key] = impact(key, baseline[key], values[key], fetch)
    today = datetime.now(timezone.utc).date()
    key, verify = plan(values, previous, today, os.environ["GITHUB_SHA"],
                       os.environ["GITHUB_EVENT_NAME"] == "workflow_dispatch")
    snapshot = dict(values=values, errors=errors, areas=areas, date=today.isoformat(), key=key, verify=verify)
    with open(os.environ["GITHUB_OUTPUT"], "a") as output:
        print("snapshot=" + compact(snapshot), file=output)
        print("verify=" + compact(verify), file=output)
    print(f"完成 {len(values)}/{len(checks)} 项检查，运行完整验证 {verify}")


def compare_install(values, actual):
    entries = sorted(actual["files"].items())
    assets = values["Assets"]
    if (values["Dalamud"] != {"tag": actual["tag"], "latest.7z": "sha256:" + actual["archive"],
                              "hashes.json": "sha256:" + actual["manifest"]}
            or actual["runtime"] != values["Runtime"] or actual["assets"] != f"soil-r2-{assets['version']}"
            or len(entries) != assets["count"]
            or hashlib.sha256(json.dumps(entries).encode()).hexdigest() != assets["entries_sha256"]):
        raise ValueError("安装结果与巡检快照不一致，请检查上游是否刚刚更新")


def verify_install(snapshot):
    with tempfile.TemporaryDirectory() as folder:
        output = Path(folder) / "install.json"
        subprocess.run(["dotnet", "tests/Soil.SmokeTests/bin/Release/net10.0/Soil.SmokeTests.dll",
                        "--stable-distribution"], env={**os.environ, "SOIL_RESULT_FILE": str(output)}, check=True)
        compare_install(snapshot["values"], json.loads(output.read_text()))
    print("框架、运行库和资源均符合本次快照，二次安装未改写下载缓存。")


def display(name, value):
    if isinstance(value, str):
        return value[:10]
    if name == "SDO-V3":
        return f"{value['view']} ({value['data']})"
    if name == "Plugins":
        return f"{value['count']} 项 · API ≤ {value['api']} · {value['sha256'][:8]}"
    if name == "Assets":
        return f"v{value['version']} · {value['count']} 个 · {value['entries_sha256'][:8]}"
    return (value.get("tag") or value["version"]) + " · " + digest(value)[:8]


def render(snapshot, baseline, previous, verdict):
    values, errors = snapshot["values"], snapshot["errors"]
    alerts, rows, observed = {}, [], {}
    key = snapshot["key"]
    failed = snapshot["verify"] and verdict != "success"
    verified = key and not failed and (snapshot["verify"] or previous.get("verified") == key)
    if failed:
        alerts["安装验证"] = key
    if verified:
        when = snapshot["date"] if snapshot["verify"] else previous["date"]
        status = f"稳定版安装及缓存复用通过（{when} UTC）"
    else:
        when = ""
        status = "构建或安装验证未通过" if failed else "分发信息不全，暂无法验证安装"
    for name, old in baseline.items():
        new = values.get(name)
        if name in errors:
            note = "检查未完成，等待重试"
            if errors[name] >= 2:
                alerts[name] = "unavailable"
                note = "连续检查未完成"
        elif new == old:
            note = "一致"
        elif isinstance(old, str):
            url = f"https://github.com/{name.split('@')[0]}/compare/{old}...{new}"
            note = f"[{snapshot['areas'][name]}]({url})"
        elif name in BUNDLE:
            note = "变化，已验证安装" if verified else "变化，待验证"
        elif name == "Plugins" and new["api"] == old["api"]:
            note = "索引变化"
        else:
            note = "人工复核"
        if name in (*BUNDLE, "Wine"):
            def identity(item):
                return [digest(item.get("tag", item.get("version"))), digest(item)]
            last = previous.get("observed", {}).get(name, identity(old))
            if new is None:
                observed[name] = last
            else:
                current = identity(new)
                replaced = current[0] == last[0] and current[1] != last[1]
                observed[name] = current
                if (replaced or (new != old and current[0] == identity(old)[0])
                        or (last == current and previous.get("alerts", {}).get(name) == "changed-" + current[1])):
                    note = "同版本内容变化，人工复核"
                    alerts[name] = "changed-" + current[1]
        if new is not None and new != old and name not in alerts:
            if name in ("SDO-V3", "Dalamud") or (name == "Plugins" and new["api"] != old["api"]):
                alerts[name] = digest(new if name != "Plugins" else new["api"])
            if name in ("AtmoOmen/FFXIVQuickLauncher", "ottercorp/FFXIVQuickLauncher",
                        "ottercorp/XIVLauncher.Core") and any(word in note for word in ("登录", "游戏启动")):
                alerts[name] = digest(new)
        current = display(name, new) if new is not None else "—"
        rows.append(f"| {name} | {display(name, old)} | {current} | {note} |")
    state = dict(verified=key if verified else "", date=when, errors=errors, alerts=alerts, observed=observed)
    attention = "、".join(alerts) or "无"
    body = "\n".join([
        MARK + compact(state) + " -->", f"**{status}**", "", f"优先复核项　{attention}", "",
        f"[查看最近巡检](https://github.com/{REPO}/actions/workflows/upstream-monitor.yml) · "
        f"[维护说明](https://github.com/{REPO}/blob/main/docs/MAINTENANCE.md)", "",
        "来源 | 对照基线 | 最新观测 | 处理建议", "--- | --- | --- | ---", *rows, "",
        "提交差异按文件路径初筛。安装验证不覆盖账号登录、游戏启动或插件实测。", "",
        "此页由 GitHub Actions 维护，内容变化时更新。请在评论区补充实测结果。"
    ])
    return body, alerts


def publish(snapshot, verdict):
    issue = dashboard()
    previous = read_state(issue)
    body, alerts = render(snapshot, json.loads(BASELINE.read_text()), previous, verdict)
    run = f"https://github.com/{REPO}/actions/runs/{os.environ['GITHUB_RUN_ID']}"
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as output:
        print(body, file=output)
        print("\n本次执行完整验证" if snapshot["verify"] else "\n本次未执行完整验证", file=output)
    if not issue:
        issue = api(ISSUES, "POST", title=TITLE, body=body)
    elif issue["body"] != body or issue["state"] == "closed":
        path = f"{ISSUES}/{issue['number']}"
        changes = [k for k, v in alerts.items() if previous.get("alerts", {}).get(k) != v]
        if changes:
            api(path + "/comments", "POST", body=f"请复核 {'、'.join(changes)}。[查看巡检记录]({run})")
        api(path, "PATCH", body=body, state="open")
    print(issue["html_url"])
    if any(count >= 2 for count in snapshot["errors"].values()):
        raise SystemExit("部分上游连续检查未完成")


if __name__ == "__main__":
    snapshot = json.loads(os.environ["SNAPSHOT"])
    if sys.argv[1:] == ["verify"]:
        verify_install(snapshot)
    elif (sys.argv[1:] == ["publish"] and os.environ["GITHUB_REPOSITORY"] == REPO
          and os.environ["GITHUB_REF"] == "refs/heads/main"):
        publish(snapshot, os.environ["VERDICT"])
    else:
        raise SystemExit("Unexpected invocation")
